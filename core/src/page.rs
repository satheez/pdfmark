//! Page geometry: boxes, rotation, and turning a spot on the page as the person sees it (top-left
//! origin, y down, in points, after the page's rotation) into the PDF's own coordinates.

use lopdf::{Dictionary, Document, Object, ObjectId};

use crate::error::{Error, Result};

/// A number from a PDF object (integer or real).
pub fn num(o: &Object) -> Option<f64> {
    match o {
        Object::Integer(i) => Some(*i as f64),
        Object::Real(r) => Some(*r),
        _ => None,
    }
}

/// Follows a reference to the object it names.
pub fn deref<'a>(doc: &'a Document, o: &'a Object) -> &'a Object {
    match o {
        Object::Reference(id) => doc.get_object(*id).unwrap_or(o),
        _ => o,
    }
}

/// A page attribute that may be set on the page or on one of its parents (MediaBox, CropBox,
/// Resources, Rotate).
pub fn inherited(doc: &Document, page_id: ObjectId, key: &[u8]) -> Option<Object> {
    let mut current = page_id;
    for _ in 0..64 {
        let node = doc.get_dictionary(current).ok()?;
        if let Ok(v) = node.get(key) {
            if !matches!(deref(doc, v), Object::Null) {
                return Some(v.clone());
            }
        }
        current = node.get(b"Parent").ok()?.as_reference().ok()?;
    }
    None
}

fn rect_of(doc: &Document, o: &Object) -> Option<[f64; 4]> {
    let arr = deref(doc, o).as_array().ok()?;
    if arr.len() != 4 {
        return None;
    }
    let v: Vec<f64> = arr.iter().filter_map(|x| num(deref(doc, x))).collect();
    if v.len() != 4 {
        return None;
    }
    let (llx, urx) = (v[0].min(v[2]), v[0].max(v[2]));
    let (lly, ury) = (v[1].min(v[3]), v[1].max(v[3]));
    if urx - llx <= 0.0 || ury - lly <= 0.0 {
        return None;
    }
    Some([llx, lly, urx, ury])
}

/// The page's visible box (CropBox, else MediaBox, else A4) and its rotation (0, 90, 180 or 270).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Geometry {
    pub bx: [f64; 4],
    pub rotate: i64,
}

pub const A4: [f64; 2] = [595.28, 841.89];
pub const LETTER: [f64; 2] = [612.0, 792.0];

impl Geometry {
    pub fn of(doc: &Document, page_id: ObjectId) -> Geometry {
        let media = inherited(doc, page_id, b"MediaBox")
            .and_then(|o| rect_of(doc, &o))
            .unwrap_or([0.0, 0.0, A4[0], A4[1]]);
        let crop = inherited(doc, page_id, b"CropBox").and_then(|o| rect_of(doc, &o));
        // A CropBox is clipped to the MediaBox.
        let bx = match crop {
            Some(c) => {
                let b = [c[0].max(media[0]), c[1].max(media[1]), c[2].min(media[2]), c[3].min(media[3])];
                if b[2] > b[0] && b[3] > b[1] {
                    b
                } else {
                    media
                }
            }
            None => media,
        };
        let rotate = inherited(doc, page_id, b"Rotate").and_then(|o| num(deref(doc, &o))).unwrap_or(0.0) as i64;
        Geometry {
            bx,
            rotate: normal_rotation(rotate),
        }
    }

    pub fn width(&self) -> f64 {
        self.bx[2] - self.bx[0]
    }
    pub fn height(&self) -> f64 {
        self.bx[3] - self.bx[1]
    }

    /// The size the person sees, after rotation.
    pub fn shown_size(&self) -> (f64, f64) {
        if self.rotate % 180 == 0 {
            (self.width(), self.height())
        } else {
            (self.height(), self.width())
        }
    }

    /// A point as shown (top-left origin, y down) to the PDF's coordinates.
    pub fn to_pdf(&self, dx: f64, dy: f64) -> (f64, f64) {
        let [llx, lly, urx, ury] = self.bx;
        match self.rotate {
            90 => (llx + dy, lly + dx),
            180 => (urx - dx, lly + dy),
            270 => (urx - dy, ury - dx),
            _ => (llx + dx, ury - dy),
        }
    }

    /// The `cm` matrix that draws a unit square (an image) upright into the shown rectangle
    /// (x, y, w, h).
    pub fn image_matrix(&self, x: f64, y: f64, w: f64, h: f64) -> [f64; 6] {
        let o = self.to_pdf(x, y + h);
        let ex = self.to_pdf(x + w, y + h);
        let ey = self.to_pdf(x, y);
        [ex.0 - o.0, ex.1 - o.1, ey.0 - o.0, ey.1 - o.1, o.0, o.1]
    }

    /// The `cm` matrix for text: one unit is one point, x along the shown baseline, y up as shown,
    /// with the origin at the shown point (x, y).
    pub fn text_matrix(&self, x: f64, y: f64) -> [f64; 6] {
        let o = self.to_pdf(x, y);
        let ex = self.to_pdf(x + 1.0, y);
        let ey = self.to_pdf(x, y - 1.0);
        [ex.0 - o.0, ex.1 - o.1, ey.0 - o.0, ey.1 - o.1, o.0, o.1]
    }
}

pub fn normal_rotation(r: i64) -> i64 {
    let r = r.rem_euclid(360);
    // Only quarter turns are valid; round anything else to the nearest one.
    ((r + 45) / 90 * 90) % 360
}

/// Page ids in reading order.
pub fn page_ids(doc: &Document) -> Vec<ObjectId> {
    doc.get_pages().into_values().collect()
}

/// The id of page `n` (counted from 1).
pub fn page_id(doc: &Document, n: u32) -> Result<ObjectId> {
    doc.get_pages()
        .get(&n)
        .copied()
        .ok_or_else(|| Error::pages(format!("page {n} is outside 1-{}", doc.get_pages().len())))
}

/// A number formatted for a content stream.
pub fn f(v: f64) -> String {
    let s = format!("{:.4}", v);
    let s = s.trim_end_matches('0').trim_end_matches('.');
    if s == "-0" || s.is_empty() {
        "0".into()
    } else {
        s.to_string()
    }
}

pub fn matrix(m: &[f64; 6]) -> String {
    m.iter().map(|v| f(*v)).collect::<Vec<_>>().join(" ")
}

/// The page's resources as a dictionary of its own (inherited and referenced resources are
/// copied in), so a change touches this page only.
pub fn own_resources(doc: &mut Document, page_id: ObjectId) -> Result<Dictionary> {
    let res = inherited(doc, page_id, b"Resources")
        .map(|o| deref(doc, &o).clone())
        .unwrap_or(Object::Dictionary(Dictionary::new()));
    let mut res = res.as_dict().cloned().unwrap_or_default();
    // Copy the sub-dictionaries we add to, so a shared one isn't changed for other pages.
    for key in [b"XObject".as_slice(), b"Font", b"ExtGState"] {
        if let Ok(v) = res.get(key) {
            let d = deref(doc, v).as_dict().cloned().unwrap_or_default();
            res.set(key, Object::Dictionary(d));
        }
    }
    Ok(res)
}

/// Puts `content` on top of the page. The page's own content is wrapped in q … Q first, so its
/// graphics state can't move what we add.
pub fn add_on_top(doc: &mut Document, page_id: ObjectId, resources: Dictionary, content: Vec<u8>) -> Result<()> {
    let before = doc.add_object(lopdf::Stream::new(Dictionary::new(), b"q\n".to_vec()));
    let mut after_bytes = b"\nQ\n".to_vec();
    after_bytes.extend_from_slice(&content);
    let mut after = lopdf::Stream::new(Dictionary::new(), after_bytes);
    let _ = after.compress();
    let after = doc.add_object(after);
    let existing: Vec<Object> = {
        let page = doc.get_dictionary(page_id)?;
        match page.get(b"Contents") {
            Ok(Object::Reference(id)) => match doc.get_object(*id) {
                Ok(Object::Array(a)) => a.clone(),
                _ => vec![Object::Reference(*id)],
            },
            Ok(Object::Array(a)) => a.clone(),
            _ => vec![],
        }
    };
    let mut contents = vec![Object::Reference(before)];
    contents.extend(existing);
    contents.push(Object::Reference(after));
    let page = doc.get_dictionary_mut(page_id)?;
    page.set("Contents", Object::Array(contents));
    page.set("Resources", Object::Dictionary(resources));
    Ok(())
}

/// A resource name not yet used in `dict` ("PmIm1", "PmIm2", …).
pub fn free_name(dict: &Dictionary, prefix: &str) -> String {
    (1..).map(|i| format!("{prefix}{i}")).find(|n| !dict.has(n.as_bytes())).unwrap()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn g(rotate: i64) -> Geometry {
        Geometry {
            bx: [0.0, 0.0, 600.0, 800.0],
            rotate,
        }
    }

    #[test]
    fn shown_points_map_to_pdf_points() {
        // Top-left as shown is the top-left of the unrotated page.
        assert_eq!(g(0).to_pdf(0.0, 0.0), (0.0, 800.0));
        // Turned a quarter clockwise, the shown top-left is the PDF's bottom-left.
        assert_eq!(g(90).to_pdf(0.0, 0.0), (0.0, 0.0));
        assert_eq!(g(90).shown_size(), (800.0, 600.0));
        assert_eq!(g(90).to_pdf(800.0, 600.0), (600.0, 800.0));
        assert_eq!(g(180).to_pdf(0.0, 0.0), (600.0, 0.0));
        assert_eq!(g(270).to_pdf(0.0, 0.0), (600.0, 800.0));
    }

    #[test]
    fn image_matrix_is_upright_without_rotation() {
        let m = g(0).image_matrix(10.0, 20.0, 100.0, 50.0);
        assert_eq!(m, [100.0, 0.0, 0.0, 50.0, 10.0, 730.0]);
    }

    #[test]
    fn rotation_rounds_to_quarter_turns() {
        assert_eq!(normal_rotation(-90), 270);
        assert_eq!(normal_rotation(450), 90);
        assert_eq!(normal_rotation(100), 90);
        assert_eq!(f(1.50), "1.5");
        assert_eq!(f(-0.00001), "0");
    }
}
