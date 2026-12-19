//! Pictures into PDFs: photos and scans as pages (Images to PDF, and pictures dropped into Merge),
//! and signature pictures placed on a page. JPEGs go in as they are, with no quality lost.

use image::{DynamicImage, GenericImageView, ImageDecoder, ImageFormat};
use lopdf::{dictionary, Dictionary, Document, Object, ObjectId, Stream};
use serde::Deserialize;

use crate::error::{Error, Result};
use crate::page::{f, A4, LETTER};

#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub enum PageSize {
    #[default]
    A4,
    Letter,
    /// The page is the size of the picture (at 150 pixels per inch), plus the margins.
    Fit,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub enum Orientation {
    /// Portrait for tall pictures, landscape for wide ones.
    #[default]
    Auto,
    Portrait,
    Landscape,
}

#[derive(Debug, Clone, Copy, PartialEq, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Layout {
    pub page_size: PageSize,
    pub orientation: Orientation,
    /// Space around the picture, in points (72 = one inch).
    pub margin: f64,
}

impl Default for Layout {
    fn default() -> Self {
        Layout {
            page_size: PageSize::A4,
            orientation: Orientation::Auto,
            margin: 24.0,
        }
    }
}

/// A picture ready to go into a PDF.
pub struct Embedded {
    pub id: ObjectId,
    pub width: u32,
    pub height: u32,
}

fn exif_orientation(bytes: &[u8], format: ImageFormat) -> image::metadata::Orientation {
    let reader = image::ImageReader::with_format(std::io::Cursor::new(bytes), format);
    match reader.into_decoder() {
        Ok(mut d) => d.orientation().unwrap_or(image::metadata::Orientation::NoTransforms),
        Err(_) => image::metadata::Orientation::NoTransforms,
    }
}

fn deflate(data: &[u8]) -> Vec<u8> {
    use std::io::Write;
    let mut e = flate2::write::ZlibEncoder::new(Vec::new(), flate2::Compression::new(8));
    let _ = e.write_all(data);
    e.finish().unwrap_or_default()
}

/// Encodes RGB pixels as a JPEG with mozjpeg (the same encoder Slimmark uses).
pub fn jpeg(rgb: &[u8], w: usize, h: usize, gray: bool, quality: u8) -> Result<Vec<u8>> {
    std::panic::catch_unwind(|| -> std::io::Result<Vec<u8>> {
        let space = if gray {
            mozjpeg::ColorSpace::JCS_GRAYSCALE
        } else {
            mozjpeg::ColorSpace::JCS_RGB
        };
        let mut c = mozjpeg::Compress::new(space);
        c.set_size(w, h);
        c.set_quality(quality as f32);
        if !gray {
            c.set_chroma_sampling_pixel_sizes((2, 2), (2, 2));
        }
        c.set_progressive_mode();
        c.set_optimize_coding(true);
        let mut started = c.start_compress(Vec::with_capacity(w * h / 6 + 1024))?;
        started.write_scanlines(rgb)?;
        started.finish()
    })
    .map_err(|_| Error::new("encodeFailed", "jpeg encoder stopped"))?
    .map_err(|e| Error::new("encodeFailed", e.to_string()))
}

fn has_alpha(img: &DynamicImage) -> bool {
    if !img.color().has_alpha() {
        return false;
    }
    img.to_rgba8().pixels().any(|p| p.0[3] != 255)
}

fn is_gray(img: &DynamicImage) -> bool {
    matches!(
        img.color(),
        image::ColorType::L8 | image::ColorType::L16 | image::ColorType::La8 | image::ColorType::La16
    )
}

/// Adds a picture file to the document as an image object. Pictures without transparency that
/// aren't PNG, GIF or BMP (photos, scans) are stored as JPEG; the rest losslessly.
pub fn embed(doc: &mut Document, path: &str) -> Result<Embedded> {
    let bytes = crate::io::read_bytes(path)?;
    embed_bytes(doc, &bytes, path)
}

pub fn embed_bytes(doc: &mut Document, bytes: &[u8], name: &str) -> Result<Embedded> {
    let format = image::guess_format(bytes).map_err(|_| Error::image(name))?;
    let orientation = exif_orientation(bytes, format);
    let upright = orientation == image::metadata::Orientation::NoTransforms;

    // A JPEG that needs no turning goes in byte for byte.
    if format == ImageFormat::Jpeg && upright {
        let reader = image::ImageReader::with_format(std::io::Cursor::new(bytes), format);
        if let Ok(d) = reader.into_decoder() {
            let (w, h) = d.dimensions();
            let space = match d.color_type() {
                image::ColorType::L8 => Some("DeviceGray"),
                image::ColorType::Rgb8 => Some("DeviceRGB"),
                _ => None,
            };
            // CMYK JPEGs (which the decoder reports as RGB after converting) are re-encoded below.
            if let (Some(space), false) = (space, crate::compress::jpeg_components(bytes) == Some(4)) {
                let stream = Stream::new(
                    dictionary! {
                        "Type" => "XObject",
                        "Subtype" => "Image",
                        "Width" => w as i64,
                        "Height" => h as i64,
                        "ColorSpace" => space,
                        "BitsPerComponent" => 8,
                        "Filter" => "DCTDecode",
                    },
                    bytes.to_vec(),
                )
                .with_compression(false);
                let id = doc.add_object(stream);
                return Ok(Embedded { id, width: w, height: h });
            }
        }
    }

    let mut img = image::load_from_memory_with_format(bytes, format).map_err(|e| Error::image(format!("{name}: {e}")))?;
    img.apply_orientation(orientation);
    let (w, h) = img.dimensions();
    if w == 0 || h == 0 {
        return Err(Error::image(name));
    }
    let alpha = has_alpha(&img);
    let gray = is_gray(&img);
    let lossless_source = matches!(format, ImageFormat::Png | ImageFormat::Gif | ImageFormat::Bmp);

    let (data, filter, space) = if !alpha && !lossless_source {
        // Photos (a turned JPEG, WebP, TIFF scans): JPEG at high quality.
        if gray {
            (
                jpeg(img.to_luma8().as_raw(), w as usize, h as usize, true, 90)?,
                "DCTDecode",
                "DeviceGray",
            )
        } else {
            (
                jpeg(img.to_rgb8().as_raw(), w as usize, h as usize, false, 90)?,
                "DCTDecode",
                "DeviceRGB",
            )
        }
    } else if gray {
        (deflate(img.to_luma8().as_raw()), "FlateDecode", "DeviceGray")
    } else {
        (deflate(img.to_rgb8().as_raw()), "FlateDecode", "DeviceRGB")
    };
    let mut dict = dictionary! {
        "Type" => "XObject",
        "Subtype" => "Image",
        "Width" => w as i64,
        "Height" => h as i64,
        "ColorSpace" => space,
        "BitsPerComponent" => 8,
        "Filter" => filter,
    };
    if alpha {
        let a: Vec<u8> = img.to_rgba8().pixels().map(|p| p.0[3]).collect();
        let mask = Stream::new(
            dictionary! {
                "Type" => "XObject",
                "Subtype" => "Image",
                "Width" => w as i64,
                "Height" => h as i64,
                "ColorSpace" => "DeviceGray",
                "BitsPerComponent" => 8,
                "Filter" => "FlateDecode",
            },
            deflate(&a),
        )
        .with_compression(false);
        let mask_id = doc.add_object(mask);
        dict.set("SMask", mask_id);
    }
    let id = doc.add_object(Stream::new(dict, data).with_compression(false));
    Ok(Embedded { id, width: w, height: h })
}

/// Page size (points) for a picture of w × h pixels.
pub fn page_for(layout: &Layout, w: u32, h: u32) -> (f64, f64) {
    let margin = layout.margin.clamp(0.0, 144.0);
    let (pw, ph) = match layout.page_size {
        PageSize::A4 => (A4[0], A4[1]),
        PageSize::Letter => (LETTER[0], LETTER[1]),
        PageSize::Fit => return (w as f64 * 72.0 / 150.0 + 2.0 * margin, h as f64 * 72.0 / 150.0 + 2.0 * margin),
    };
    let landscape = match layout.orientation {
        Orientation::Portrait => false,
        Orientation::Landscape => true,
        Orientation::Auto => w > h,
    };
    if landscape {
        (ph, pw)
    } else {
        (pw, ph)
    }
}

/// Where the picture sits on the page: as large as fits inside the margins, centred, never
/// enlarged past 150 pixels per inch on a fixed page size.
pub fn placement(layout: &Layout, page: (f64, f64), w: u32, h: u32) -> [f64; 4] {
    let margin = layout.margin.clamp(0.0, 144.0);
    let (aw, ah) = ((page.0 - 2.0 * margin).max(1.0), (page.1 - 2.0 * margin).max(1.0));
    let (w, h) = (w as f64, h as f64);
    let mut scale = (aw / w).min(ah / h);
    if layout.page_size != PageSize::Fit {
        // Small pictures aren't blown up past 60 pixels per inch, so they don't turn into a blur.
        scale = scale.min(1.2);
    }
    let (dw, dh) = (w * scale, h * scale);
    [(page.0 - dw) / 2.0, (page.1 - dh) / 2.0, dw, dh]
}

/// Adds a page holding one picture, under `pages_id`, as object `id`.
pub fn image_page(doc: &mut Document, pages_id: ObjectId, id: ObjectId, path: &str, layout: &Layout) -> Result<()> {
    let img = embed(doc, path)?;
    let page = page_for(layout, img.width, img.height);
    let [x, y, w, h] = placement(layout, page, img.width, img.height);
    let content = format!("q {} 0 0 {} {} {} cm /Im1 Do Q\n", f(w), f(h), f(x), f(y));
    let mut stream = Stream::new(Dictionary::new(), content.into_bytes());
    let _ = stream.compress();
    let content_id = doc.add_object(stream);
    let page_dict = dictionary! {
        "Type" => "Page",
        "Parent" => pages_id,
        "MediaBox" => vec![0.into(), 0.into(), Object::Real(page.0), Object::Real(page.1)],
        "Resources" => dictionary! {
            "XObject" => dictionary! { "Im1" => img.id },
        },
        "Contents" => content_id,
    };
    doc.objects.insert(id, Object::Dictionary(page_dict));
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn page_follows_the_picture() {
        let l = Layout::default();
        assert_eq!(page_for(&l, 4000, 3000), (A4[1], A4[0]));
        assert_eq!(page_for(&l, 3000, 4000), (A4[0], A4[1]));
        let fit = Layout {
            page_size: PageSize::Fit,
            margin: 0.0,
            ..l
        };
        assert_eq!(page_for(&fit, 1500, 300), (720.0, 144.0));
    }

    #[test]
    fn picture_is_centred_inside_the_margins() {
        let l = Layout::default();
        let [x, y, w, h] = placement(&l, (A4[0], A4[1]), 3000, 4000);
        assert!((x - (A4[0] - w) / 2.0).abs() < 1e-9 && (y - (A4[1] - h) / 2.0).abs() < 1e-9);
        assert!(w <= A4[0] - 48.0 + 1e-9 && h <= A4[1] - 48.0 + 1e-9);
        // A tiny picture isn't blown up to fill the page.
        let [_, _, w, _] = placement(&l, (A4[0], A4[1]), 100, 100);
        assert!(w < 150.0);
    }
}
