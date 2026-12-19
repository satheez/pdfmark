//! Fillable forms (AcroForm): lists the fields, and fills them. Text fields get a new look
//! (appearance) so every reader shows the value, Windows' own PDF viewer included.

use std::collections::{BTreeMap, HashMap, HashSet};

use lopdf::{dictionary, Dictionary, Document, Object, ObjectId, StringFormat};
use serde::Serialize;
use serde_json::Value;

use crate::error::{Error, Result};
use crate::page::{deref, f, num};
use crate::stamp::{literal, text_width, win_ansi};

#[derive(Debug, Clone, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Field {
    /// Full name ("person.address.city"), used to fill it.
    pub name: String,
    /// What the form calls it for people (the tooltip), or the last part of the name.
    pub label: String,
    /// text, checkbox, radio, choice, signature or button.
    pub kind: String,
    pub value: Value,
    /// For radio buttons and choice lists.
    pub options: Vec<String>,
    pub multiline: bool,
    pub read_only: bool,
    pub max_length: Option<i64>,
    /// Page number (from 1) of the field's first widget, 0 if unknown.
    pub page: u32,
}

/// A PDF text string as Rust text (UTF-16 with a byte-order mark, else PDFDocEncoding ≈ Latin-1).
pub fn text_of(bytes: &[u8]) -> String {
    if bytes.len() >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF {
        let units: Vec<u16> = bytes[2..]
            .chunks(2)
            .filter(|c| c.len() == 2)
            .map(|c| u16::from_be_bytes([c[0], c[1]]))
            .collect();
        return String::from_utf16_lossy(&units);
    }
    if bytes.len() >= 3 && bytes[..3] == [0xEF, 0xBB, 0xBF] {
        return String::from_utf8_lossy(&bytes[3..]).into_owned();
    }
    bytes.iter().map(|&b| b as char).collect()
}

/// Rust text as a PDF text string: plain bytes for ASCII, UTF-16 with a byte-order mark otherwise.
pub fn pdf_text(s: &str) -> Object {
    if s.is_ascii() {
        return Object::String(s.as_bytes().to_vec(), StringFormat::Literal);
    }
    let mut bytes = vec![0xFE, 0xFF];
    for u in s.encode_utf16() {
        bytes.extend_from_slice(&u.to_be_bytes());
    }
    Object::String(bytes, StringFormat::Hexadecimal)
}

fn string_of(doc: &Document, o: &Object) -> Option<String> {
    match deref(doc, o) {
        Object::String(b, _) => Some(text_of(b)),
        Object::Name(n) => Some(String::from_utf8_lossy(n).into_owned()),
        _ => None,
    }
}

struct Node {
    id: ObjectId,
    name: String,
    /// Inherited values: field type, flags, value, options, default look.
    ft: Option<Vec<u8>>,
    ff: i64,
}

fn dict(doc: &Document, id: ObjectId) -> Option<&Dictionary> {
    doc.get_dictionary(id).ok()
}

/// The top-level fields: those the form lists, then any widget on a page that the form doesn't
/// list (some PDF writers leave them out, or leave out the form dictionary altogether).
fn roots(doc: &Document) -> Vec<ObjectId> {
    let mut out: Vec<ObjectId> = crate::assemble::acro_form_of(doc)
        .and_then(|form| {
            form.get(b"Fields")
                .ok()
                .map(|f| deref(doc, f).as_array().cloned().unwrap_or_default())
        })
        .unwrap_or_default()
        .iter()
        .filter_map(|r| r.as_reference().ok())
        .collect();
    let mut known: HashSet<ObjectId> = out.iter().copied().collect();
    for page in doc.get_pages().values() {
        let Some(annots) = dict(doc, *page)
            .and_then(|p| p.get(b"Annots").ok())
            .and_then(|a| deref(doc, a).as_array().ok())
        else {
            continue;
        };
        for a in annots {
            let Ok(id) = a.as_reference() else { continue };
            let Some(d) = dict(doc, id) else { continue };
            if d.get(b"Subtype").and_then(|s| s.as_name()).ok() != Some(b"Widget".as_slice()) {
                continue;
            }
            let mut current = id;
            for _ in 0..32 {
                match dict(doc, current)
                    .and_then(|d| d.get(b"Parent").ok())
                    .and_then(|p| p.as_reference().ok())
                {
                    Some(parent) => current = parent,
                    None => break,
                }
            }
            if known.insert(current) {
                out.push(current);
            }
        }
    }
    out
}

/// Terminal fields: fields whose kids (if any) are only widgets.
fn terminals(doc: &Document) -> Vec<Node> {
    let roots = roots(doc);
    let mut out = Vec::new();
    let mut stack: Vec<(ObjectId, String, Option<Vec<u8>>, i64)> = roots.iter().rev().map(|id| (*id, String::new(), None, 0)).collect();
    let mut seen = HashSet::new();
    while let Some((id, parent_name, parent_ft, parent_ff)) = stack.pop() {
        if !seen.insert(id) || seen.len() > 20_000 {
            continue;
        }
        let Some(d) = dict(doc, id) else { continue };
        let part = d.get(b"T").ok().and_then(|t| string_of(doc, t));
        let name = match (&part, parent_name.is_empty()) {
            (Some(p), true) => p.clone(),
            (Some(p), false) => format!("{parent_name}.{p}"),
            (None, _) => parent_name.clone(),
        };
        let ft = d.get(b"FT").ok().and_then(|o| o.as_name().ok().map(|n| n.to_vec())).or(parent_ft);
        let ff = d
            .get(b"Ff")
            .ok()
            .and_then(|o| num(deref(doc, o)))
            .map(|v| v as i64)
            .unwrap_or(parent_ff);
        let kids: Vec<ObjectId> = d
            .get(b"Kids")
            .ok()
            .map(|k| deref(doc, k).as_array().cloned().unwrap_or_default())
            .unwrap_or_default()
            .iter()
            .filter_map(|k| k.as_reference().ok())
            .collect();
        let field_kids: Vec<ObjectId> = kids
            .iter()
            .copied()
            .filter(|k| dict(doc, *k).map(|kd| kd.has(b"T")).unwrap_or(false))
            .collect();
        if field_kids.is_empty() {
            out.push(Node { id, name, ft, ff });
        } else {
            for k in field_kids.into_iter().rev() {
                stack.push((k, name.clone(), ft.clone(), ff));
            }
        }
    }
    out
}

/// The widgets (on-page boxes) of a terminal field: its widget kids, or the field itself.
fn widgets(doc: &Document, id: ObjectId) -> Vec<ObjectId> {
    let Some(d) = dict(doc, id) else { return vec![] };
    let kids: Vec<ObjectId> = d
        .get(b"Kids")
        .ok()
        .map(|k| deref(doc, k).as_array().cloned().unwrap_or_default())
        .unwrap_or_default()
        .iter()
        .filter_map(|k| k.as_reference().ok())
        .collect();
    if kids.is_empty() {
        vec![id]
    } else {
        kids
    }
}

/// The names of a checkbox or radio widget's "on" looks (anything but Off).
fn on_states(doc: &Document, widget: ObjectId) -> Vec<String> {
    let Some(d) = dict(doc, widget) else { return vec![] };
    let Some(ap) = d.get(b"AP").ok().and_then(|a| deref(doc, a).as_dict().ok()) else {
        return vec![];
    };
    let Some(n) = ap.get(b"N").ok().and_then(|n| deref(doc, n).as_dict().ok()) else {
        return vec![];
    };
    n.iter()
        .map(|(k, _)| String::from_utf8_lossy(k).into_owned())
        .filter(|k| k != "Off")
        .collect()
}

fn widget_pages(doc: &Document) -> HashMap<ObjectId, u32> {
    let mut map = HashMap::new();
    for (n, page) in doc.get_pages() {
        if let Some(annots) = dict(doc, page)
            .and_then(|p| p.get(b"Annots").ok())
            .and_then(|a| deref(doc, a).as_array().ok())
        {
            for a in annots {
                if let Ok(id) = a.as_reference() {
                    map.entry(id).or_insert(n);
                }
            }
        }
    }
    map
}

const READ_ONLY: i64 = 1;
const MULTILINE: i64 = 1 << 12;
const PUSH_BUTTON: i64 = 1 << 16;
const RADIO: i64 = 1 << 15;

fn kind(node: &Node) -> &'static str {
    match node.ft.as_deref() {
        Some(b"Tx") => "text",
        Some(b"Btn") if node.ff & PUSH_BUTTON != 0 => "button",
        Some(b"Btn") if node.ff & RADIO != 0 => "radio",
        Some(b"Btn") => "checkbox",
        Some(b"Ch") => "choice",
        Some(b"Sig") => "signature",
        _ => "unknown",
    }
}

fn inherited_field(doc: &Document, id: ObjectId, key: &[u8]) -> Option<Object> {
    let mut current = id;
    for _ in 0..32 {
        let d = dict(doc, current)?;
        if let Ok(v) = d.get(key) {
            return Some(deref(doc, v).clone());
        }
        current = d.get(b"Parent").ok()?.as_reference().ok()?;
    }
    None
}

pub fn list(doc: &Document) -> Vec<Field> {
    let pages = widget_pages(doc);
    terminals(doc)
        .into_iter()
        .filter_map(|node| {
            let k = kind(&node);
            if k == "unknown" || k == "button" {
                return None;
            }
            let d = dict(doc, node.id)?;
            let ws = widgets(doc, node.id);
            let page = ws.iter().find_map(|w| pages.get(w).copied()).unwrap_or(0);
            let label = d
                .get(b"TU")
                .ok()
                .and_then(|t| string_of(doc, t))
                .filter(|s| !s.trim().is_empty())
                .unwrap_or_else(|| node.name.rsplit('.').next().unwrap_or(&node.name).to_string());
            let v = inherited_field(doc, node.id, b"V");
            let mut options = Vec::new();
            let value = match k {
                "checkbox" => Value::Bool(v.as_ref().and_then(|o| o.as_name().ok()).map(|n| n != b"Off").unwrap_or(false)),
                "radio" => {
                    let mut seen = HashSet::new();
                    for w in &ws {
                        for s in on_states(doc, *w) {
                            if seen.insert(s.clone()) {
                                options.push(s);
                            }
                        }
                    }
                    v.as_ref()
                        .and_then(|o| string_of(doc, o))
                        .filter(|s| s != "Off")
                        .map(Value::String)
                        .unwrap_or(Value::Null)
                }
                "choice" => {
                    if let Some(Object::Array(opts)) = inherited_field(doc, node.id, b"Opt") {
                        for o in opts {
                            let o = deref(doc, &o).clone();
                            let s = match &o {
                                // [export value, shown text]: fill with the export value.
                                Object::Array(pair) if !pair.is_empty() => string_of(doc, &pair[0]),
                                other => string_of(doc, other),
                            };
                            if let Some(s) = s {
                                options.push(s);
                            }
                        }
                    }
                    match &v {
                        Some(Object::Array(a)) => a.first().and_then(|o| string_of(doc, o)).map(Value::String).unwrap_or(Value::Null),
                        Some(o) => string_of(doc, o).map(Value::String).unwrap_or(Value::Null),
                        None => Value::Null,
                    }
                }
                "signature" => Value::Null,
                _ => v
                    .as_ref()
                    .and_then(|o| string_of(doc, o))
                    .map(Value::String)
                    .unwrap_or(Value::String(String::new())),
            };
            Some(Field {
                name: node.name.clone(),
                label,
                kind: k.to_string(),
                value,
                options,
                multiline: node.ff & MULTILINE != 0,
                read_only: node.ff & READ_ONLY != 0,
                max_length: inherited_field(doc, node.id, b"MaxLen").and_then(|o| o.as_i64().ok()),
                page,
            })
        })
        .collect()
}

/// The font size in a default-appearance string such as "/Helv 0 Tf 0 g" (0 means auto).
fn da_font_size(da: &str) -> f64 {
    let parts: Vec<&str> = da.split_whitespace().collect();
    parts
        .iter()
        .position(|p| *p == "Tf")
        .and_then(|i| i.checked_sub(1))
        .and_then(|i| parts[i].parse().ok())
        .unwrap_or(0.0)
}

fn da_color(da: &str) -> String {
    let parts: Vec<&str> = da.split_whitespace().collect();
    for (i, p) in parts.iter().enumerate() {
        match *p {
            "g" if i >= 1 => return format!("{} g", parts[i - 1]),
            "rg" if i >= 3 => return format!("{} {} {} rg", parts[i - 3], parts[i - 2], parts[i - 1]),
            _ => {}
        }
    }
    "0 g".into()
}

fn widget_rect(doc: &Document, w: ObjectId) -> Option<[f64; 4]> {
    let r = dict(doc, w)?.get(b"Rect").ok()?;
    let a = deref(doc, r).as_array().ok()?;
    let v: Vec<f64> = a.iter().filter_map(|o| num(deref(doc, o))).collect();
    if v.len() != 4 {
        return None;
    }
    Some([v[0].min(v[2]), v[1].min(v[3]), v[0].max(v[2]), v[1].max(v[3])])
}

/// Draws a text field's value into its widget, in Helvetica. Text Helvetica can't show (Tamil,
/// Sinhala) gets no drawn look: readers then draw it themselves (NeedAppearances).
fn text_appearance(doc: &mut Document, widget: ObjectId, value: &str, multiline: bool, da: &str) {
    let Some(rect) = widget_rect(doc, widget) else { return };
    let (w, h) = (rect[2] - rect[0], rect[3] - rect[1]);
    let Some(bytes) = win_ansi(value) else {
        if let Ok(d) = doc.get_dictionary_mut(widget) {
            d.remove(b"AP");
        }
        return;
    };
    let mut size = da_font_size(da);
    let lines: Vec<&[u8]> = if multiline {
        bytes.split(|b| *b == b'\n').collect()
    } else {
        vec![&bytes[..]]
    };
    if size <= 0.0 {
        size = if multiline { 10.0f64.min(h - 4.0) } else { (h * 0.7).min(12.0) };
        let widest = lines.iter().map(|l| text_width(l)).fold(0.0, f64::max).max(0.01);
        if !multiline {
            size = size.min((w - 4.0) / widest);
        }
    }
    let size = size.max(4.0);
    let font = doc.add_object(dictionary! {
        "Type" => "Font",
        "Subtype" => "Type1",
        "BaseFont" => "Helvetica",
        "Encoding" => "WinAnsiEncoding",
    });
    let mut content = format!(
        "/Tx BMC q 1 1 {} {} re W n BT /Helv {} Tf {} ",
        f(w - 2.0),
        f(h - 2.0),
        f(size),
        da_color(da)
    )
    .into_bytes();
    if multiline {
        let leading = size * 1.15;
        content.extend_from_slice(format!("{} TL 2 {} Td ", f(leading), f(h - 2.0 - size)).as_bytes());
        for (i, line) in lines.iter().enumerate() {
            if i > 0 {
                content.extend_from_slice(b"T* ");
            }
            content.extend_from_slice(&literal(line));
            content.extend_from_slice(b" Tj ");
        }
    } else {
        let baseline = (h - size) / 2.0 + size * 0.22;
        content.extend_from_slice(format!("2 {} Td ", f(baseline)).as_bytes());
        content.extend_from_slice(&literal(&bytes));
        content.extend_from_slice(b" Tj ");
    }
    content.extend_from_slice(b"ET Q EMC");
    let stream = lopdf::Stream::new(
        dictionary! {
            "Type" => "XObject",
            "Subtype" => "Form",
            "BBox" => vec![0.into(), 0.into(), w.into(), h.into()],
            "Resources" => dictionary! { "Font" => dictionary! { "Helv" => font } },
        },
        content,
    );
    let ap = doc.add_object(stream);
    if let Ok(d) = doc.get_dictionary_mut(widget) {
        d.set("AP", dictionary! { "N" => ap });
    }
}

fn set_value(doc: &mut Document, id: ObjectId, v: Object) -> Result<()> {
    doc.get_dictionary_mut(id).map_err(|e| Error::damaged(e.to_string()))?.set("V", v);
    Ok(())
}

/// Fills fields by full name. true/false for checkboxes; the option for radio buttons and
/// choices; text for text fields. Returns how many were filled; unknown names are an error.
pub fn fill(doc: &mut Document, values: &BTreeMap<String, Value>) -> Result<usize> {
    if values.is_empty() {
        return Err(Error::request("no values"));
    }
    let nodes = terminals(doc);
    let by_name: HashMap<String, usize> = nodes.iter().enumerate().map(|(i, n)| (n.name.clone(), i)).collect();
    let form_da = crate::assemble::acro_form_of(doc)
        .and_then(|f| {
            f.get(b"DA")
                .ok()
                .and_then(|d| d.as_str().ok().map(|s| String::from_utf8_lossy(s).into_owned()))
        })
        .unwrap_or_else(|| "/Helv 0 Tf 0 g".into());
    let mut filled = 0;
    for (name, value) in values {
        let i = *by_name.get(name).ok_or_else(|| Error::new("unknownField", name.clone()))?;
        let node = &nodes[i];
        if node.ff & READ_ONLY != 0 {
            continue;
        }
        let ws = widgets(doc, node.id);
        match kind(node) {
            "text" => {
                let text = match value {
                    Value::String(s) => s.clone(),
                    Value::Null => String::new(),
                    other => other.to_string(),
                };
                let max = inherited_field(doc, node.id, b"MaxLen").and_then(|o| o.as_i64().ok());
                let text: String = match max {
                    Some(m) if m > 0 => text.chars().take(m as usize).collect(),
                    _ => text,
                };
                set_value(doc, node.id, pdf_text(&text))?;
                let da = inherited_field(doc, node.id, b"DA")
                    .and_then(|o| o.as_str().ok().map(|s| String::from_utf8_lossy(s).into_owned()))
                    .unwrap_or_else(|| form_da.clone());
                for w in ws {
                    text_appearance(doc, w, &text, node.ff & MULTILINE != 0, &da);
                }
            }
            "checkbox" => {
                let on = match value {
                    Value::Bool(b) => *b,
                    Value::String(s) => !(s.is_empty() || s == "Off" || s == "false"),
                    _ => false,
                };
                let state = if on {
                    ws.iter().flat_map(|w| on_states(doc, *w)).next().unwrap_or_else(|| "Yes".into())
                } else {
                    "Off".into()
                };
                set_value(doc, node.id, Object::Name(state.clone().into_bytes()))?;
                for w in ws {
                    let has = on_states(doc, w).contains(&state);
                    let look = if on && has { state.clone() } else { "Off".into() };
                    if let Ok(d) = doc.get_dictionary_mut(w) {
                        d.set("AS", Object::Name(look.into_bytes()));
                    }
                }
            }
            "radio" => {
                let choice = match value {
                    Value::String(s) => s.clone(),
                    _ => "Off".into(),
                };
                set_value(doc, node.id, Object::Name(choice.clone().into_bytes()))?;
                for w in ws {
                    let look = if on_states(doc, w).contains(&choice) {
                        choice.clone()
                    } else {
                        "Off".into()
                    };
                    if let Ok(d) = doc.get_dictionary_mut(w) {
                        d.set("AS", Object::Name(look.into_bytes()));
                    }
                }
            }
            "choice" => {
                let text = match value {
                    Value::String(s) => s.clone(),
                    Value::Null => String::new(),
                    other => other.to_string(),
                };
                set_value(doc, node.id, pdf_text(&text))?;
                // Readers draw the chosen item themselves.
                for w in ws {
                    if let Ok(d) = doc.get_dictionary_mut(w) {
                        d.remove(b"AP");
                    }
                }
            }
            _ => continue,
        }
        filled += 1;
    }
    ensure_form(doc);
    Ok(filled)
}

/// Makes sure the document has a form dictionary that lists every field, with a default font, and
/// asks readers to redraw fields whose look we couldn't draw.
fn ensure_form(doc: &mut Document) {
    let all = roots(doc);
    let existing = match doc.catalog().ok().and_then(|c| c.get(b"AcroForm").ok().cloned()) {
        Some(Object::Reference(id)) => Some(id),
        Some(Object::Dictionary(d)) => Some(doc.add_object(d)),
        _ => None,
    };
    let form_id = match existing {
        Some(id) => id,
        None => {
            let helv = doc.add_object(dictionary! {
                "Type" => "Font", "Subtype" => "Type1", "BaseFont" => "Helvetica", "Encoding" => "WinAnsiEncoding",
            });
            doc.add_object(dictionary! {
                "DA" => Object::string_literal("/Helv 0 Tf 0 g"),
                "DR" => dictionary! { "Font" => dictionary! { "Helv" => helv } },
            })
        }
    };
    if let Ok(c) = doc.catalog_mut() {
        c.set("AcroForm", form_id);
    }
    if let Ok(form) = doc.get_dictionary_mut(form_id) {
        form.set("Fields", Object::Array(all.into_iter().map(Object::Reference).collect()));
        form.set("NeedAppearances", true);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn strings_round_trip() {
        assert_eq!(text_of(b"Name"), "Name");
        if let Object::String(b, _) = pdf_text("பெயர்") {
            assert_eq!(text_of(&b), "பெயர்");
        } else {
            panic!("not a string");
        }
        assert_eq!(da_font_size("/Helv 12 Tf 0 g"), 12.0);
        assert_eq!(da_color("/Helv 0 Tf 1 0 0 rg"), "1 0 0 rg");
    }
}
