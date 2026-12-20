//! Crops pages: trims margins off each side, as the page is seen. Only the visible box (CropBox)
//! changes, so nothing on the page is lost, and every reader shows the trimmed page.

use lopdf::{Document, Object};
use serde::Deserialize;

use crate::draw::chosen_pages;
use crate::error::{Error, Result};
use crate::page::{page_id, Geometry};

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Crop {
    /// Points to trim off each side of the page as it is shown.
    #[serde(default)]
    pub top: f64,
    #[serde(default)]
    pub right: f64,
    #[serde(default)]
    pub bottom: f64,
    #[serde(default)]
    pub left: f64,
    /// Pages, as typed; every page when missing.
    #[serde(default)]
    pub pages: Option<String>,
}

/// The smallest page a crop may leave, in points (half an inch).
pub const SMALLEST: f64 = 36.0;

/// Crops the chosen pages and returns how many were cropped.
pub fn crop(doc: &mut Document, c: &Crop) -> Result<usize> {
    let (top, right, bottom, left) = (c.top.max(0.0), c.right.max(0.0), c.bottom.max(0.0), c.left.max(0.0));
    if top + right + bottom + left <= 0.0 {
        return Err(Error::request("nothing to trim"));
    }
    let pages = chosen_pages(doc, c.pages.as_deref())?;
    let mut boxes = Vec::new();
    for n in &pages {
        let id = page_id(doc, *n)?;
        let geo = Geometry::of(doc, id);
        let (w, h) = geo.shown_size();
        if w - left - right < SMALLEST || h - top - bottom < SMALLEST {
            return Err(Error::new("cropTooMuch", format!("page {n} would be too small")));
        }
        let a = geo.to_pdf(left, top);
        let b = geo.to_pdf(w - right, h - bottom);
        boxes.push((id, [a.0.min(b.0), a.1.min(b.1), a.0.max(b.0), a.1.max(b.1)]));
    }
    for (id, bx) in boxes {
        let page = doc.get_dictionary_mut(id)?;
        page.set(
            "CropBox",
            Object::Array(bx.iter().map(|v| Object::Real((*v * 100.0).round() / 100.0)).collect()),
        );
    }
    Ok(pages.len())
}
