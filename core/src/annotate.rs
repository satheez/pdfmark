//! Comments and markings: highlight, underline, strike out, rectangles, ellipses, freehand pen and
//! sticky notes. They go in as real PDF annotations, each with its own look (appearance), so other
//! readers show them and can still move, edit or delete them.
//!
//! Positions are as the person sees the page: points from the top-left corner, after rotation.

use lopdf::{dictionary, Dictionary, Document, Object, ObjectId, Stream};
use serde::Deserialize;

use crate::draw::color_op;
use crate::error::{Error, Result};
use crate::forms::pdf_text;
use crate::page::{f, page_id, Geometry};
use crate::stamp::parse_color;

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Annotation {
    /// Page number, from 1.
    pub page: u32,
    /// highlight, underline, strikeout, rectangle, ellipse, ink or note.
    pub kind: String,
    #[serde(default)]
    pub x: f64,
    #[serde(default)]
    pub y: f64,
    #[serde(default)]
    pub width: f64,
    #[serde(default)]
    pub height: f64,
    /// "#rrggbb".
    #[serde(default)]
    pub color: Option<String>,
    /// 0–1; highlights default to see-through.
    #[serde(default)]
    pub opacity: Option<f64>,
    /// Line width in points, for shapes, lines and the pen.
    #[serde(default)]
    pub line_width: Option<f64>,
    /// For the pen: each stroke as a list of [x, y] points.
    #[serde(default)]
    pub strokes: Vec<Vec<[f64; 2]>>,
    /// A note's text, or a comment on any other mark.
    #[serde(default)]
    pub text: Option<String>,
}

const KINDS: &[&str] = &["highlight", "underline", "strikeout", "rectangle", "ellipse", "ink", "note"];

fn default_color(kind: &str) -> &'static str {
    match kind {
        "highlight" => "#ffd400",
        "note" => "#ffd400",
        "underline" => "#2563eb",
        "strikeout" => "#dc2626",
        _ => "#dc2626",
    }
}

/// The smallest box around these PDF points.
fn bounds(points: &[(f64, f64)]) -> [f64; 4] {
    let mut b = [f64::MAX, f64::MAX, f64::MIN, f64::MIN];
    for (x, y) in points {
        b[0] = b[0].min(*x);
        b[1] = b[1].min(*y);
        b[2] = b[2].max(*x);
        b[3] = b[3].max(*y);
    }
    b
}

fn grow(b: [f64; 4], by: f64) -> [f64; 4] {
    [b[0] - by, b[1] - by, b[2] + by, b[3] + by]
}

fn rect_object(b: &[f64; 4]) -> Object {
    Object::Array(b.iter().map(|v| Object::Real((v * 100.0).round() / 100.0)).collect())
}

fn color_object(c: (f64, f64, f64)) -> Object {
    Object::Array(vec![Object::Real(c.0), Object::Real(c.1), Object::Real(c.2)])
}

/// Four control points per quarter make a circle-like curve.
const KAPPA: f64 = 0.552_284_75;

fn ellipse_path(b: [f64; 4]) -> String {
    let (cx, cy) = ((b[0] + b[2]) / 2.0, (b[1] + b[3]) / 2.0);
    let (rx, ry) = ((b[2] - b[0]) / 2.0, (b[3] - b[1]) / 2.0);
    let (kx, ky) = (rx * KAPPA, ry * KAPPA);
    format!(
        "{} {} m {} {} {} {} {} {} c {} {} {} {} {} {} c {} {} {} {} {} {} c {} {} {} {} {} {} c h",
        f(cx + rx),
        f(cy),
        f(cx + rx),
        f(cy + ky),
        f(cx + kx),
        f(cy + ry),
        f(cx),
        f(cy + ry),
        f(cx - kx),
        f(cy + ry),
        f(cx - rx),
        f(cy + ky),
        f(cx - rx),
        f(cy),
        f(cx - rx),
        f(cy - ky),
        f(cx - kx),
        f(cy - ry),
        f(cx),
        f(cy - ry),
        f(cx + kx),
        f(cy - ry),
        f(cx + rx),
        f(cy - ky),
        f(cx + rx),
        f(cy),
    )
}

fn unique_name() -> String {
    let mut n = [0u8; 8];
    let _ = getrandom::fill(&mut n);
    format!("pdfmark-{}", n.iter().map(|b| format!("{b:02x}")).collect::<String>())
}

/// Adds the annotations and returns how many went on.
pub fn annotate(doc: &mut Document, items: &[Annotation]) -> Result<usize> {
    if items.is_empty() {
        return Err(Error::request("nothing to add"));
    }
    for item in items {
        if !KINDS.contains(&item.kind.as_str()) {
            return Err(Error::request(format!("unknown kind {}", item.kind)));
        }
    }
    let mut added = 0;
    for item in items {
        let page = page_id(doc, item.page)?;
        let geo = Geometry::of(doc, page);
        let annot = build(doc, &geo, page, item)?;
        let id = doc.add_object(annot);
        attach(doc, page, id)?;
        added += 1;
    }
    Ok(added)
}

/// Puts an annotation in the page's list.
pub fn attach(doc: &mut Document, page: ObjectId, annot: ObjectId) -> Result<()> {
    let existing = doc.get_dictionary(page)?.get(b"Annots").ok().cloned();
    match existing {
        Some(Object::Reference(list)) if doc.get_object(list).map(|o| o.as_array().is_ok()).unwrap_or(false) => {
            if let Ok(Object::Array(a)) = doc.get_object_mut(list) {
                a.push(Object::Reference(annot));
            }
        }
        Some(Object::Array(mut a)) => {
            a.push(Object::Reference(annot));
            doc.get_dictionary_mut(page)?.set("Annots", Object::Array(a));
        }
        _ => {
            doc.get_dictionary_mut(page)?
                .set("Annots", Object::Array(vec![Object::Reference(annot)]));
        }
    }
    Ok(())
}

fn build(doc: &mut Document, geo: &Geometry, page: ObjectId, item: &Annotation) -> Result<Dictionary> {
    let kind = item.kind.as_str();
    let color = parse_color(Some(item.color.as_deref().unwrap_or(default_color(kind))));
    let lw = item.line_width.unwrap_or(2.0).clamp(0.25, 40.0);
    let (x, y, w, h) = (item.x, item.y, item.width, item.height);
    let corners = |x: f64, y: f64, w: f64, h: f64| {
        [
            geo.to_pdf(x, y),
            geo.to_pdf(x + w, y),
            geo.to_pdf(x, y + h),
            geo.to_pdf(x + w, y + h),
        ]
    };
    if kind != "ink" && kind != "note" && !(w > 0.0 && h > 0.0) {
        return Err(Error::request("the box has no size"));
    }

    let mut extra = Dictionary::new();
    let mut gs: Option<Dictionary> = None;
    let (subtype, rect, content): (&str, [f64; 4], String) = match kind {
        "highlight" | "underline" | "strikeout" => {
            let q = corners(x, y, w, h);
            // Top-left, top-right, bottom-left, bottom-right, as readers expect.
            let quad: Vec<Object> = q.iter().flat_map(|(a, b)| [Object::Real(*a), Object::Real(*b)]).collect();
            extra.set("QuadPoints", Object::Array(quad));
            let rect = bounds(&q);
            let content = match kind {
                "highlight" => {
                    gs = Some(
                        dictionary! { "Type" => "ExtGState", "BM" => "Multiply", "ca" => item.opacity.unwrap_or(0.55).clamp(0.05, 1.0) },
                    );
                    format!(
                        "/G0 gs {} {} {} {} {} re f",
                        color_op(color, false),
                        f(rect[0]),
                        f(rect[1]),
                        f(rect[2] - rect[0]),
                        f(rect[3] - rect[1])
                    )
                }
                _ => {
                    // A line under, or through the middle of, the box as shown.
                    let thick = (h * 0.07).clamp(0.75, 3.0);
                    let at = if kind == "underline" { y + h - thick / 2.0 } else { y + h * 0.55 };
                    let (a, b) = (geo.to_pdf(x, at), geo.to_pdf(x + w, at));
                    format!(
                        "{} {} w {} {} m {} {} l S",
                        color_op(color, true),
                        f(thick),
                        f(a.0),
                        f(a.1),
                        f(b.0),
                        f(b.1)
                    )
                }
            };
            let sub = match kind {
                "highlight" => "Highlight",
                "underline" => "Underline",
                _ => "StrikeOut",
            };
            (sub, rect, content)
        }
        "rectangle" | "ellipse" => {
            let rect = bounds(&corners(x, y, w, h));
            let inner = grow(rect, -lw / 2.0);
            extra.set("BS", dictionary! { "W" => lw, "S" => "S" });
            let path = if kind == "rectangle" {
                format!(
                    "{} {} {} {} re",
                    f(inner[0]),
                    f(inner[1]),
                    f(inner[2] - inner[0]),
                    f(inner[3] - inner[1])
                )
            } else {
                ellipse_path(inner)
            };
            let content = format!("{} {} w {} S", color_op(color, true), f(lw), path);
            (if kind == "rectangle" { "Square" } else { "Circle" }, rect, content)
        }
        "ink" => {
            let strokes: Vec<Vec<(f64, f64)>> = item
                .strokes
                .iter()
                .filter(|s| !s.is_empty())
                .map(|s| s.iter().map(|p| geo.to_pdf(p[0], p[1])).collect())
                .collect();
            if strokes.is_empty() {
                return Err(Error::request("the pen has no strokes"));
            }
            let all: Vec<(f64, f64)> = strokes.iter().flatten().copied().collect();
            let rect = grow(bounds(&all), lw);
            let list: Vec<Object> = strokes
                .iter()
                .map(|s| Object::Array(s.iter().flat_map(|(a, b)| [Object::Real(*a), Object::Real(*b)]).collect()))
                .collect();
            extra.set("InkList", Object::Array(list));
            extra.set("BS", dictionary! { "W" => lw, "S" => "S" });
            let mut content = format!("{} {} w 1 J 1 j", color_op(color, true), f(lw));
            for s in &strokes {
                content.push_str(&format!(" {} {} m", f(s[0].0), f(s[0].1)));
                if s.len() == 1 {
                    // A dot.
                    content.push_str(&format!(" {} {} l", f(s[0].0 + 0.01), f(s[0].1)));
                }
                for p in &s[1..] {
                    content.push_str(&format!(" {} {} l", f(p.0), f(p.1)));
                }
                content.push_str(" S");
            }
            ("Ink", rect, content)
        }
        _ => {
            // A note: a small yellow paper icon at the spot; its text opens in the reader.
            let (px, py) = geo.to_pdf(x, y);
            let s = 22.0;
            let rect = [px, py - s, px + s, py];
            extra.set("Name", "Comment");
            extra.set("Open", false);
            let content = format!(
                "{} 0 0 0 RG 0.75 w {} {} {} {} re B 0.3 0.3 0.3 RG 1 w {} {} m {} {} l {} {} m {} {} l {} {} m {} {} l S",
                color_op(color, false),
                f(rect[0] + 1.0),
                f(rect[1] + 1.0),
                f(s - 2.0),
                f(s - 2.0),
                f(rect[0] + 5.0),
                f(rect[1] + 15.0),
                f(rect[0] + 17.0),
                f(rect[1] + 15.0),
                f(rect[0] + 5.0),
                f(rect[1] + 11.0),
                f(rect[0] + 17.0),
                f(rect[1] + 11.0),
                f(rect[0] + 5.0),
                f(rect[1] + 7.0),
                f(rect[0] + 13.0),
                f(rect[1] + 7.0),
            );
            ("Text", rect, content)
        }
    };

    let mut res = Dictionary::new();
    if let Some(g) = gs {
        res.set("ExtGState", dictionary! { "G0" => g });
    }
    let appearance = doc.add_object(Stream::new(
        dictionary! {
            "Type" => "XObject",
            "Subtype" => "Form",
            "BBox" => rect_object(&rect),
            "Resources" => res,
        },
        content.into_bytes(),
    ));
    let mut annot = dictionary! {
        "Type" => "Annot",
        "Subtype" => subtype,
        "Rect" => rect_object(&rect),
        "C" => color_object(color),
        "P" => page,
        "NM" => Object::string_literal(unique_name()),
        // Print it; notes keep their size and stay upright when zooming and turning.
        "F" => if kind == "note" { 28 } else { 4 },
        "AP" => dictionary! { "N" => appearance },
    };
    if kind != "highlight" {
        if let Some(o) = item.opacity {
            annot.set("CA", o.clamp(0.05, 1.0));
        }
    }
    if let Some(t) = item.text.as_deref().map(str::trim).filter(|t| !t.is_empty()) {
        annot.set("Contents", pdf_text(t));
    } else if kind == "note" {
        return Err(Error::request("a note needs text"));
    }
    for (k, v) in extra.into_iter() {
        annot.set(k, v);
    }
    Ok(annot)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ellipse_starts_and_ends_on_the_right() {
        let p = ellipse_path([0.0, 0.0, 20.0, 10.0]);
        assert!(p.starts_with("20 5 m"), "{p}");
        assert!(p.ends_with("20 5 c h"), "{p}");
    }
}
