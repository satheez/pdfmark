//! Small pieces the page tools share: which pages a job covers, and the font and transparency
//! resources they draw with.

use lopdf::{dictionary, Dictionary, Document, Object, ObjectId};

use crate::error::{Error, Result};
use crate::page::{f, free_name};
use crate::ranges;

/// The pages typed ("1-3, 5"), in order without repeats, or every page when nothing was typed.
pub fn chosen_pages(doc: &Document, typed: Option<&str>) -> Result<Vec<u32>> {
    let count = doc.get_pages().len() as u32;
    if count == 0 {
        return Err(Error::pages("the document has no pages"));
    }
    match typed.map(str::trim).filter(|t| !t.is_empty()) {
        None => Ok((1..=count).collect()),
        Some(text) => {
            let mut seen = std::collections::HashSet::new();
            Ok(ranges::pages(&ranges::parse(text, count)?)
                .into_iter()
                .filter(|p| seen.insert(*p))
                .collect())
        }
    }
}

/// A Helvetica (WinAnsi) font object, to share between pages.
pub fn helvetica_object(doc: &mut Document) -> ObjectId {
    doc.add_object(dictionary! {
        "Type" => "Font",
        "Subtype" => "Type1",
        "BaseFont" => "Helvetica",
        "Encoding" => "WinAnsiEncoding",
    })
}

/// Adds a font to the page's resources and returns its resource name.
pub fn add_font(res: &mut Dictionary, font: ObjectId) -> String {
    let mut fonts = res.get(b"Font").ok().and_then(|o| o.as_dict().ok().cloned()).unwrap_or_default();
    let name = free_name(&fonts, "PmF");
    fonts.set(name.as_bytes(), font);
    res.set("Font", Object::Dictionary(fonts));
    name
}

/// Adds a picture to the page's resources and returns its resource name.
pub fn add_xobject(res: &mut Dictionary, id: ObjectId) -> String {
    let mut xobjects = res.get(b"XObject").ok().and_then(|o| o.as_dict().ok().cloned()).unwrap_or_default();
    let name = free_name(&xobjects, "PmIm");
    xobjects.set(name.as_bytes(), id);
    res.set("XObject", Object::Dictionary(xobjects));
    name
}

/// Adds a graphics state with this opacity (0–1) to the resources and returns its name, or None
/// when the drawing is fully opaque and needs none.
pub fn opacity(res: &mut Dictionary, alpha: f64, blend: Option<&str>) -> Option<String> {
    let alpha = alpha.clamp(0.0, 1.0);
    if alpha >= 0.999 && blend.is_none() {
        return None;
    }
    let mut states = res
        .get(b"ExtGState")
        .ok()
        .and_then(|o| o.as_dict().ok().cloned())
        .unwrap_or_default();
    let name = free_name(&states, "PmGs");
    let mut gs = dictionary! { "Type" => "ExtGState", "ca" => alpha, "CA" => alpha };
    if let Some(b) = blend {
        gs.set("BM", Object::Name(b.as_bytes().to_vec()));
    }
    states.set(name.as_bytes(), Object::Dictionary(gs));
    res.set("ExtGState", Object::Dictionary(states));
    Some(name)
}

/// "r g b rg" (fill) or "RG" (stroke) for a colour.
pub fn color_op(c: (f64, f64, f64), stroke: bool) -> String {
    format!("{} {} {} {}", f(c.0), f(c.1), f(c.2), if stroke { "RG" } else { "rg" })
}

/// A 2D matrix product, in the PDF's row-vector order: `a` applied first, then `b`.
pub fn then(a: [f64; 6], b: [f64; 6]) -> [f64; 6] {
    [
        a[0] * b[0] + a[1] * b[2],
        a[0] * b[1] + a[1] * b[3],
        a[2] * b[0] + a[3] * b[2],
        a[2] * b[1] + a[3] * b[3],
        a[4] * b[0] + a[5] * b[2] + b[4],
        a[4] * b[1] + a[5] * b[3] + b[5],
    ]
}

/// A turn of `degrees` counter-clockwise.
pub fn rotation(degrees: f64) -> [f64; 6] {
    let (s, c) = degrees.to_radians().sin_cos();
    [c, s, -s, c, 0.0, 0.0]
}

pub fn translation(x: f64, y: f64) -> [f64; 6] {
    [1.0, 0.0, 0.0, 1.0, x, y]
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn matrices_compose_in_order() {
        // Move right 10, then turn a quarter: (0,0) ends at (0,10).
        let m = then(translation(10.0, 0.0), rotation(90.0));
        let (x, y) = (m[4], m[5]);
        assert!(x.abs() < 1e-9 && (y - 10.0).abs() < 1e-9, "{m:?}");
    }
}
