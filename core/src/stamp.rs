//! Puts signatures and text on pages. Positions are as the person sees the page: points from the
//! top-left corner, after the page's rotation, so the apps never deal with PDF coordinates.

use lopdf::{dictionary, Document, Object};
use serde::Deserialize;

use crate::error::{Error, Result};
use crate::page::{f, matrix, Geometry};

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Item {
    /// Page number, from 1.
    pub page: u32,
    pub x: f64,
    pub y: f64,
    pub width: f64,
    pub height: f64,
    /// A picture to place (a signature, a stamp). PNG transparency is kept.
    #[serde(default)]
    pub image: Option<String>,
    /// Text to place. Written as real text in Helvetica when every character fits that font;
    /// otherwise `image` (the app's picture of the same text) is used, so Tamil, Sinhala and
    /// other scripts still look right.
    #[serde(default)]
    pub text: Option<String>,
    /// Text size in points; 0 or missing fits the text to the box height.
    #[serde(default)]
    pub font_size: f64,
    /// "#rrggbb", black by default.
    #[serde(default)]
    pub color: Option<String>,
}

/// The text in Windows-1252 (what Helvetica's WinAnsi encoding covers), or None if a character
/// doesn't fit.
pub fn win_ansi(text: &str) -> Option<Vec<u8>> {
    let (bytes, _, had_errors) = encoding_rs::WINDOWS_1252.encode(text);
    if had_errors {
        return None;
    }
    Some(bytes.into_owned())
}

/// A PDF literal string: ( ) and \ escaped.
pub fn literal(bytes: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(bytes.len() + 2);
    out.push(b'(');
    for &b in bytes {
        match b {
            b'(' | b')' | b'\\' => {
                out.push(b'\\');
                out.push(b);
            }
            b'\r' => out.extend_from_slice(b"\\r"),
            b'\n' => out.extend_from_slice(b"\\n"),
            _ => out.push(b),
        }
    }
    out.push(b')');
    out
}

pub fn parse_color(c: Option<&str>) -> (f64, f64, f64) {
    let Some(c) = c else { return (0.0, 0.0, 0.0) };
    let hex = c.trim().trim_start_matches('#');
    if hex.len() != 6 {
        return (0.0, 0.0, 0.0);
    }
    let v = |i: usize| u8::from_str_radix(&hex[i..i + 2], 16).map(|x| x as f64 / 255.0).unwrap_or(0.0);
    (v(0), v(2), v(4))
}

/// Helvetica widths (per 1000 units) for the printable ASCII range, to fit text to its box.
const HELVETICA: [u16; 95] = [
    278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278,
    278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722,
    667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556,
    556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
];

/// The width of WinAnsi text in Helvetica at size 1.
pub fn text_width(bytes: &[u8]) -> f64 {
    bytes.iter().map(|&b| if (32..127).contains(&b) { HELVETICA[(b - 32) as usize] } else { 556 } as f64).sum::<f64>() / 1000.0
}

/// Places the items and returns how many went on.
pub fn stamp(doc: &mut Document, items: &[Item]) -> Result<usize> {
    if items.is_empty() {
        return Err(Error::request("nothing to place"));
    }
    let pages = doc.get_pages();
    let mut placed = 0;
    for item in items {
        let page_id = *pages
            .get(&item.page)
            .ok_or_else(|| Error::pages(format!("page {} is outside 1-{}", item.page, pages.len())))?;
        if !(item.width > 0.0 && item.height > 0.0) {
            return Err(Error::request("the box has no size"));
        }
        let geo = Geometry::of(doc, page_id);
        let mut res = crate::page::own_resources(doc, page_id)?;
        let mut content = String::new();
        let encoded = item.text.as_deref().filter(|t| !t.trim().is_empty()).and_then(win_ansi);
        if let Some(bytes) = encoded {
            let mut fonts = res.get(b"Font").ok().and_then(|o| o.as_dict().ok().cloned()).unwrap_or_default();
            let name = crate::page::free_name(&fonts, "PmF");
            let font = doc.add_object(dictionary! {
                "Type" => "Font",
                "Subtype" => "Type1",
                "BaseFont" => "Helvetica",
                "Encoding" => "WinAnsiEncoding",
            });
            fonts.set(name.as_bytes(), font);
            res.set("Font", Object::Dictionary(fonts));
            let width1 = text_width(&bytes).max(0.01);
            let mut size = if item.font_size > 0.0 { item.font_size } else { item.height / 1.15 };
            // Shrink to fit the box's width.
            size = size.min(item.width / width1).max(1.0);
            let (r, g, b) = parse_color(item.color.as_deref());
            // Baseline a little above the bottom of the box, leaving room for descenders.
            let baseline_y = item.y + item.height - (item.height - size) / 2.0 - size * 0.21;
            let m = geo.text_matrix(item.x, baseline_y);
            content.push_str(&format!(
                "q {} cm BT /{} {} Tf {} {} {} rg 0 0 Td ",
                matrix(&m),
                name,
                f(size),
                f(r),
                f(g),
                f(b)
            ));
            let mut bytes_content = content.into_bytes();
            bytes_content.extend_from_slice(&literal(&bytes));
            bytes_content.extend_from_slice(b" Tj ET Q\n");
            crate::page::add_on_top(doc, page_id, res, bytes_content)?;
        } else if let Some(path) = item.image.as_deref() {
            let img = crate::images::embed(doc, path)?;
            let mut xobjects = res.get(b"XObject").ok().and_then(|o| o.as_dict().ok().cloned()).unwrap_or_default();
            let name = crate::page::free_name(&xobjects, "PmIm");
            xobjects.set(name.as_bytes(), img.id);
            res.set("XObject", Object::Dictionary(xobjects));
            let m = geo.image_matrix(item.x, item.y, item.width, item.height);
            content.push_str(&format!("q {} cm /{} Do Q\n", matrix(&m), name));
            crate::page::add_on_top(doc, page_id, res, content.into_bytes())?;
        } else if item.text.is_some() {
            return Err(Error::new("textNeedsImage", "this text needs a picture of it to be placed"));
        } else {
            return Err(Error::request("an item needs text or a picture"));
        }
        placed += 1;
    }
    Ok(placed)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn text_encoding() {
        assert!(win_ansi("Café – €5").is_some());
        assert!(win_ansi("தமிழ்").is_none());
        assert_eq!(literal(b"a(b)\\"), b"(a\\(b\\)\\\\)".to_vec());
        assert_eq!(parse_color(Some("#ff0000")), (1.0, 0.0, 0.0));
        assert!((text_width(b"Hello") - 2.278).abs() < 1e-9);
    }
}
