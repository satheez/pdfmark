//! Watermarks and page numbers: text or a picture drawn on top of pages. Positions are worked out
//! on the page as the person sees it, so turned pages get them the right way up.

use lopdf::Document;
use serde::Deserialize;

use crate::draw::{add_font, add_xobject, chosen_pages, color_op, helvetica_object, opacity, rotation, then, translation};
use crate::error::{Error, Result};
use crate::page::{add_on_top, f, matrix, own_resources, page_id, Geometry};
use crate::stamp::{literal, parse_color, text_width, win_ansi};

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Watermark {
    /// Text to write across the pages.
    #[serde(default)]
    pub text: Option<String>,
    /// A picture to put on the pages. With `text`, it is the app's picture of that text, used when
    /// Helvetica can't show it (Tamil, for example).
    #[serde(default)]
    pub image: Option<String>,
    /// Text size in points.
    #[serde(default = "default_watermark_size")]
    pub font_size: f64,
    /// For a picture: its width on the page as a share of the page's width (0.4 = 40%).
    #[serde(default = "default_image_share")]
    pub image_width: f64,
    #[serde(default)]
    pub color: Option<String>,
    /// 0 (invisible) to 1 (solid).
    #[serde(default = "default_opacity")]
    pub opacity: f64,
    /// Degrees, counter-clockwise; 45 runs from bottom-left to top-right.
    #[serde(default = "default_angle")]
    pub angle: f64,
    /// Repeat it across the whole page instead of once in the middle.
    #[serde(default)]
    pub tile: bool,
    /// Pages, as typed ("1-3, 5"); every page when missing.
    #[serde(default)]
    pub pages: Option<String>,
}

fn default_watermark_size() -> f64 {
    60.0
}
fn default_image_share() -> f64 {
    0.4
}
fn default_opacity() -> f64 {
    0.25
}
fn default_angle() -> f64 {
    45.0
}

/// What one watermark is: text in Helvetica, or a picture of a given size.
enum Mark {
    Text { bytes: Vec<u8>, size: f64, width: f64 },
    Picture { id: lopdf::ObjectId, aspect: f64 },
}

/// Puts the watermark on the chosen pages and returns how many pages got it.
pub fn watermark(doc: &mut Document, w: &Watermark) -> Result<usize> {
    let pages = chosen_pages(doc, w.pages.as_deref())?;
    let text = w.text.as_deref().map(str::trim).filter(|t| !t.is_empty());
    let size = w.font_size.clamp(4.0, 400.0);
    let mark = match (text.and_then(win_ansi), w.image.as_deref()) {
        (Some(bytes), _) => {
            let width = text_width(&bytes) * size;
            Mark::Text { bytes, size, width }
        }
        (None, Some(path)) => {
            let img = crate::images::embed(doc, path)?;
            Mark::Picture {
                id: img.id,
                aspect: img.height as f64 / (img.width.max(1)) as f64,
            }
        }
        (None, None) if text.is_some() => return Err(Error::new("textNeedsImage", "this text needs a picture of it to be placed")),
        (None, None) => return Err(Error::request("a watermark needs text or a picture")),
    };
    let font = match mark {
        Mark::Text { .. } => Some(helvetica_object(doc)),
        Mark::Picture { .. } => None,
    };
    let (r, g, b) = parse_color(w.color.as_deref().or(Some("#9ca3af")));
    for n in &pages {
        let id = page_id(doc, *n)?;
        let geo = Geometry::of(doc, id);
        let (pw, ph) = geo.shown_size();
        let mut res = own_resources(doc, id)?;
        let mut content = String::from("q ");
        if let Some(gs) = opacity(&mut res, w.opacity, None) {
            content.push_str(&format!("/{gs} gs "));
        }
        // The mark's own box, centred on (0, 0), before turning.
        let (bw, bh, draw) = match &mark {
            Mark::Text { bytes, size, width } => {
                let name = add_font(&mut res, font.unwrap());
                let mut body = format!("BT /{} {} Tf {} ", name, f(*size), color_op((r, g, b), false)).into_bytes();
                body.extend_from_slice(b"0 0 Td ");
                body.extend_from_slice(&literal(bytes));
                body.extend_from_slice(b" Tj ET");
                // Text starts at its baseline's left end; move it so the box is centred.
                (*width, size * 0.72, (translation(-width / 2.0, -size * 0.36), body))
            }
            Mark::Picture { id, aspect } => {
                let name = add_xobject(&mut res, *id);
                let (iw, ih) = if text.is_some() {
                    // A picture of text: as tall as the text would be.
                    let ih = size * 1.2;
                    (ih / aspect.max(0.01), ih)
                } else {
                    let iw = pw * w.image_width.clamp(0.02, 1.0);
                    (iw, iw * aspect)
                };
                (
                    iw,
                    ih,
                    ([iw, 0.0, 0.0, ih, -iw / 2.0, -ih / 2.0], format!("/{name} Do").into_bytes()),
                )
            }
        };
        let turn = rotation(w.angle);
        let mut spots = Vec::new();
        if w.tile {
            let (s, c) = w.angle.to_radians().sin_cos();
            // The space the turned box takes up, plus a gap.
            let ew = (bw * c).abs() + (bh * s).abs();
            let eh = (bw * s).abs() + (bh * c).abs();
            let gap = (bw.min(bh) * 1.5).max(36.0);
            let (sx, sy) = (ew + gap, eh + gap);
            let mut row = 0;
            let mut y = -eh;
            while y < ph + eh && spots.len() < 600 {
                let mut x = -ew + if row % 2 == 1 { sx / 2.0 } else { 0.0 };
                while x < pw + ew && spots.len() < 600 {
                    spots.push((x, y));
                    x += sx;
                }
                y += sy;
                row += 1;
            }
        } else {
            spots.push((pw / 2.0, ph / 2.0));
        }
        let mut bytes = content.into_bytes();
        for (x, y) in spots {
            let m = then(then(draw.0, turn), geo.text_matrix(x, y));
            bytes.extend_from_slice(format!("q {} cm ", matrix(&m)).as_bytes());
            bytes.extend_from_slice(&draw.1);
            bytes.extend_from_slice(b" Q ");
        }
        bytes.extend_from_slice(b"Q\n");
        add_on_top(doc, id, res, bytes)?;
    }
    Ok(pages.len())
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PageNumbers {
    /// topLeft, topCenter, topRight, bottomLeft, bottomCenter or bottomRight.
    #[serde(default = "default_position")]
    pub position: String,
    /// What to write: {n} is the page's number and {total} the last number.
    #[serde(default = "default_format")]
    pub format: String,
    /// The number the first chosen page gets.
    #[serde(default = "one")]
    pub start: i64,
    #[serde(default = "default_number_size")]
    pub font_size: f64,
    #[serde(default)]
    pub color: Option<String>,
    /// Distance from the page's edge, in points.
    #[serde(default = "default_margin")]
    pub margin: f64,
    /// Pages to number, as typed; every page when missing.
    #[serde(default)]
    pub pages: Option<String>,
}

fn default_position() -> String {
    "bottomCenter".into()
}
fn default_format() -> String {
    "{n}".into()
}
fn one() -> i64 {
    1
}
fn default_number_size() -> f64 {
    11.0
}
fn default_margin() -> f64 {
    28.0
}

/// The text one page gets.
pub fn number_text(format: &str, n: i64, total: i64) -> String {
    format.replace("{n}", &n.to_string()).replace("{total}", &total.to_string())
}

/// Numbers the chosen pages and returns how many were numbered.
pub fn page_numbers(doc: &mut Document, p: &PageNumbers) -> Result<usize> {
    let pages = chosen_pages(doc, p.pages.as_deref())?;
    if p.format.trim().is_empty() {
        return Err(Error::request("no format"));
    }
    let total = p.start + pages.len() as i64 - 1;
    // Check every page's text first, so nothing is half done.
    let texts: Vec<Vec<u8>> = pages
        .iter()
        .enumerate()
        .map(|(i, _)| win_ansi(&number_text(&p.format, p.start + i as i64, total)))
        .collect::<Option<Vec<_>>>()
        .ok_or_else(|| Error::new("textNeedsImage", "page numbers are written in Helvetica"))?;
    let size = p.font_size.clamp(4.0, 72.0);
    let margin = p.margin.max(0.0);
    let color = parse_color(p.color.as_deref());
    let font = helvetica_object(doc);
    let pos = p.position.to_ascii_lowercase();
    for (n, bytes) in pages.iter().zip(texts) {
        let id = page_id(doc, *n)?;
        let geo = Geometry::of(doc, id);
        let (pw, ph) = geo.shown_size();
        let width = text_width(&bytes) * size;
        let x = if pos.ends_with("left") {
            margin
        } else if pos.ends_with("right") {
            pw - margin - width
        } else {
            (pw - width) / 2.0
        };
        let y = if pos.starts_with("top") {
            margin + size * 0.72
        } else {
            ph - margin
        };
        let mut res = own_resources(doc, id)?;
        let name = add_font(&mut res, font);
        let mut content = format!(
            "q {} cm BT /{} {} Tf {} 0 0 Td ",
            matrix(&geo.text_matrix(x, y)),
            name,
            f(size),
            color_op(color, false)
        )
        .into_bytes();
        content.extend_from_slice(&literal(&bytes));
        content.extend_from_slice(b" Tj ET Q\n");
        add_on_top(doc, id, res, content)?;
    }
    Ok(pages.len())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn number_formats() {
        assert_eq!(number_text("Page {n} of {total}", 3, 12), "Page 3 of 12");
        assert_eq!(number_text("- {n} -", 1, 1), "- 1 -");
    }
}
