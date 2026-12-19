//! Makes PDFs smaller: pictures are shrunk to a sensible size for the page and saved again as
//! JPEG (with mozjpeg, as in Slimmark), unused objects are dropped and the rest is packed into
//! compressed object streams. Text and drawings stay sharp. "Fit under X MB" tries steadily
//! smaller settings until the file fits.

use lopdf::{Document, Object, ObjectId};
use serde::{Deserialize, Serialize};

use crate::error::{Error, Result};
use crate::images::jpeg;
use crate::io::{to_bytes, Packing};

#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize, Serialize, Default)]
#[serde(rename_all = "camelCase")]
pub enum Preset {
    /// Barely visible change: pictures up to 2400 pixels, JPEG quality 80.
    High,
    /// Good for sharing: 1700 pixels, quality 65.
    #[default]
    Medium,
    /// Smallest: 1200 pixels, quality 50.
    Small,
}

/// One rung of the ladder: the longest side a picture may have, and the JPEG quality.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub struct Step {
    pub max_side: u32,
    pub quality: u8,
}

/// Settings from gentlest to strongest. Presets start at their own rung; a target size walks on.
pub const LADDER: [Step; 7] = [
    Step {
        max_side: 2400,
        quality: 80,
    },
    Step {
        max_side: 1700,
        quality: 65,
    },
    Step {
        max_side: 1200,
        quality: 50,
    },
    Step {
        max_side: 1000,
        quality: 42,
    },
    Step {
        max_side: 800,
        quality: 35,
    },
    Step {
        max_side: 640,
        quality: 28,
    },
    Step {
        max_side: 480,
        quality: 22,
    },
];

impl Preset {
    pub fn rung(self) -> usize {
        match self {
            Preset::High => 0,
            Preset::Medium => 1,
            Preset::Small => 2,
        }
    }
}

#[derive(Debug, Clone, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Outcome {
    pub bytes: Vec<u8>,
    pub step: usize,
    pub images_changed: usize,
    pub images_seen: usize,
}

enum Space {
    Gray,
    Rgb,
}

fn color_space(doc: &Document, cs: Option<&Object>) -> Option<Space> {
    let cs = cs?;
    let cs = crate::page::deref(doc, cs);
    match cs {
        Object::Name(n) if n == b"DeviceRGB" || n == b"CalRGB" => Some(Space::Rgb),
        Object::Name(n) if n == b"DeviceGray" || n == b"CalGray" => Some(Space::Gray),
        Object::Array(a) if !a.is_empty() => match a[0].as_name().ok()? {
            b"ICCBased" => {
                let stream = crate::page::deref(doc, a.get(1)?).as_stream().ok()?;
                match stream.dict.get(b"N").ok().and_then(|n| n.as_i64().ok())? {
                    3 => Some(Space::Rgb),
                    1 => Some(Space::Gray),
                    _ => None,
                }
            }
            b"CalRGB" => Some(Space::Rgb),
            b"CalGray" => Some(Space::Gray),
            _ => None,
        },
        _ => None,
    }
}

fn filters(stream: &lopdf::Stream) -> Vec<Vec<u8>> {
    match stream.dict.get(b"Filter") {
        Ok(Object::Name(n)) => vec![n.clone()],
        Ok(Object::Array(a)) => a.iter().filter_map(|o| o.as_name().ok().map(|n| n.to_vec())).collect(),
        _ => vec![],
    }
}

/// Decoded pixels of an image we know how to re-save, or None to leave it as it is.
fn pixels(doc: &Document, id: ObjectId) -> Option<(image::DynamicImage, bool)> {
    let stream = doc.get_object(id).ok()?.as_stream().ok()?;
    let d = &stream.dict;
    if d.get(b"Subtype").ok()?.as_name().ok()? != b"Image" {
        return None;
    }
    // Masks, odd bit depths, colour maps and decode arrays stay untouched.
    if d.get(b"ImageMask").and_then(|o| o.as_bool()).unwrap_or(false) || d.has(b"Decode") {
        return None;
    }
    if d.get(b"BitsPerComponent").ok().and_then(|o| o.as_i64().ok()) != Some(8) {
        return None;
    }
    let space = color_space(doc, d.get(b"ColorSpace").ok())?;
    let w = d.get(b"Width").ok()?.as_i64().ok()? as u32;
    let h = d.get(b"Height").ok()?.as_i64().ok()? as u32;
    if w < 16 || h < 16 || (w as u64) * (h as u64) > 80_000_000 {
        return None;
    }
    let f = filters(stream);
    let gray = matches!(space, Space::Gray);
    if f == [b"DCTDecode".to_vec()] {
        let img = image::load_from_memory_with_format(&stream.content, image::ImageFormat::Jpeg).ok()?;
        if img.width() != w || img.height() != h {
            return None;
        }
        // Four-component (CMYK) JPEGs keep their own colours.
        if jpeg_components(&stream.content) != Some(if gray { 1 } else { 3 }) {
            return None;
        }
        return Some((img, true));
    }
    if f.is_empty() || f == [b"FlateDecode".to_vec()] {
        let raw = stream
            .decompressed_content()
            .ok()
            .or_else(|| if f.is_empty() { Some(stream.content.clone()) } else { None })?;
        let comps = if gray { 1 } else { 3 };
        if raw.len() != (w as usize) * (h as usize) * comps {
            return None;
        }
        let img = if gray {
            image::DynamicImage::ImageLuma8(image::GrayImage::from_raw(w, h, raw)?)
        } else {
            image::DynamicImage::ImageRgb8(image::RgbImage::from_raw(w, h, raw)?)
        };
        return Some((img, false));
    }
    None
}

/// Number of colour components in a JPEG's frame header.
pub fn jpeg_components(bytes: &[u8]) -> Option<u8> {
    let mut i = 2;
    while i + 9 < bytes.len() {
        if bytes[i] != 0xFF {
            i += 1;
            continue;
        }
        let marker = bytes[i + 1];
        if (0xC0..=0xCF).contains(&marker) && marker != 0xC4 && marker != 0xC8 && marker != 0xCC {
            return Some(bytes[i + 9]);
        }
        if marker == 0xD8 || marker == 0xFF || (0xD0..=0xD7).contains(&marker) || marker == 0x01 {
            i += if marker == 0xFF { 1 } else { 2 };
            continue;
        }
        let len = ((bytes[i + 2] as usize) << 8) | bytes[i + 3] as usize;
        i += 2 + len;
    }
    None
}

/// Whether a lossless picture looks like a photo (many colours) rather than a diagram or a
/// screenshot, which JPEG would smear.
fn photo_like(img: &image::DynamicImage) -> bool {
    let rgb = img.to_rgb8();
    let mut seen = std::collections::HashSet::new();
    let step = ((rgb.width() as u64 * rgb.height() as u64) / 20_000).max(1) as usize;
    for p in rgb.pixels().step_by(step) {
        seen.insert(p.0);
        if seen.len() > 512 {
            return true;
        }
    }
    false
}

/// Re-saves every picture it can at this rung. Returns (changed, seen).
fn shrink_images(doc: &mut Document, step: Step) -> (usize, usize) {
    let ids: Vec<ObjectId> = doc
        .objects
        .iter()
        .filter(|(_, o)| {
            o.as_stream()
                .map(|s| s.dict.get(b"Subtype").and_then(|t| t.as_name()).ok() == Some(b"Image".as_slice()))
                .unwrap_or(false)
        })
        .map(|(id, _)| *id)
        .collect();
    let (mut changed, mut seen) = (0, 0);
    for id in ids {
        let Some((img, was_jpeg)) = pixels(doc, id) else { continue };
        seen += 1;
        if !was_jpeg && !photo_like(&img) {
            continue;
        }
        let (w, h) = (img.width(), img.height());
        let long = w.max(h);
        let img = if long > step.max_side {
            let scale = step.max_side as f64 / long as f64;
            let nw = ((w as f64 * scale).round() as u32).max(1);
            let nh = ((h as f64 * scale).round() as u32).max(1);
            img.resize_exact(nw, nh, image::imageops::FilterType::Lanczos3)
        } else {
            img
        };
        let gray = matches!(img.color(), image::ColorType::L8 | image::ColorType::La8);
        let encoded = if gray {
            jpeg(
                img.to_luma8().as_raw(),
                img.width() as usize,
                img.height() as usize,
                true,
                step.quality,
            )
        } else {
            jpeg(
                img.to_rgb8().as_raw(),
                img.width() as usize,
                img.height() as usize,
                false,
                step.quality,
            )
        };
        let Ok(encoded) = encoded else { continue };
        let Ok(Object::Stream(stream)) = doc.get_object_mut(id) else {
            continue;
        };
        if encoded.len() >= stream.content.len() {
            continue;
        }
        stream.dict.set("Filter", "DCTDecode");
        stream.dict.remove(b"DecodeParms");
        stream.dict.set("Width", img.width() as i64);
        stream.dict.set("Height", img.height() as i64);
        stream.dict.set("BitsPerComponent", 8);
        stream.set_content(encoded);
        stream.allows_compression = false;
        changed += 1;
    }
    (changed, seen)
}

/// Things that only make a file bigger: page thumbnails, editor private data, XMP duplicates of
/// the info dictionary are left; thumbnails and private data go.
fn drop_extras(doc: &mut Document) {
    for page in crate::page::page_ids(doc) {
        if let Ok(d) = doc.get_dictionary_mut(page) {
            d.remove(b"Thumb");
            d.remove(b"PieceInfo");
        }
    }
    if let Ok(catalog) = doc.catalog_mut() {
        catalog.remove(b"PieceInfo");
    }
}

fn one_pass(original: &Document, rung: usize) -> Result<Outcome> {
    let mut doc = original.clone();
    let (changed, seen) = shrink_images(&mut doc, LADDER[rung]);
    drop_extras(&mut doc);
    doc.prune_objects();
    doc.delete_zero_length_streams();
    doc.compress();
    let bytes = to_bytes(&mut doc, Packing::Tight)?;
    Ok(Outcome {
        bytes,
        step: rung,
        images_changed: changed,
        images_seen: seen,
    })
}

/// Compresses at the preset, or, with a target, at the gentlest rung (starting from the preset)
/// that fits under `target_bytes`. Returns the smallest attempt when none fits, with `fits`
/// false. Never returns something bigger than `original_size`: then the original bytes come back.
pub fn compress(original: &Document, original_bytes: &[u8], preset: Preset, target_bytes: Option<u64>) -> Result<(Outcome, bool)> {
    let start = preset.rung();
    let mut best: Option<Outcome> = None;
    let last = if target_bytes.is_some() { LADDER.len() - 1 } else { start };
    for rung in start..=last {
        let attempt = one_pass(original, rung)?;
        let size = attempt.bytes.len() as u64;
        let better = best.as_ref().map(|b| attempt.bytes.len() < b.bytes.len()).unwrap_or(true);
        if better {
            best = Some(attempt);
        }
        if let Some(t) = target_bytes {
            if size <= t {
                break;
            }
            // No pictures left to shrink: more rungs won't help.
            if best.as_ref().map(|b| b.images_seen == 0).unwrap_or(false) {
                break;
            }
        }
    }
    let mut best = best.ok_or_else(|| Error::new("internal", "nothing compressed"))?;
    if best.bytes.len() >= original_bytes.len() {
        best.bytes = original_bytes.to_vec();
        best.images_changed = 0;
    }
    let fits = target_bytes.map(|t| best.bytes.len() as u64 <= t).unwrap_or(true);
    Ok((best, fits))
}
