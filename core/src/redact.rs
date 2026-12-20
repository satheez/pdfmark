//! Redaction: blacks out parts of pages for good. The app draws each page with the black boxes on
//! it and hands over that picture; the engine replaces the page's whole content with the picture,
//! removes its links, comments and form fields, and drops everything nothing points to any more,
//! so the hidden text can't be copied, searched or recovered from the saved file.

use std::collections::HashSet;

use lopdf::{dictionary, Dictionary, Document, Object, ObjectId, Stream};
use serde::Deserialize;

use crate::draw::add_xobject;
use crate::error::{Error, Result};
use crate::page::{deref, matrix, page_id, Geometry};

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct RedactedPage {
    /// Page number, from 1.
    pub page: u32,
    /// The page drawn upright, as shown, with the black boxes on it.
    pub image: String,
}

/// Replaces the pages and returns how many were replaced.
pub fn redact(doc: &mut Document, pages: &[RedactedPage]) -> Result<usize> {
    if pages.is_empty() {
        return Err(Error::request("nothing to black out"));
    }
    let mut removed: HashSet<ObjectId> = HashSet::new();
    let mut done = HashSet::new();
    for p in pages {
        if !done.insert(p.page) {
            continue;
        }
        let id = page_id(doc, p.page)?;
        let geo = Geometry::of(doc, id);
        let (w, h) = geo.shown_size();
        let img = crate::images::embed(doc, &p.image)?;
        let mut res = Dictionary::new();
        let name = add_xobject(&mut res, img.id);
        let content = format!("q {} cm /{} Do Q\n", matrix(&geo.image_matrix(0.0, 0.0, w, h)), name);
        let mut stream = Stream::new(Dictionary::new(), content.into_bytes());
        let _ = stream.compress();
        let content_id = doc.add_object(stream);
        // Keep the visible box and turn; everything that could hold the old content goes.
        let mut fresh = Dictionary::new();
        for key in [b"MediaBox".as_slice(), b"CropBox"] {
            if let Some(v) = crate::page::inherited(doc, id, key) {
                fresh.set(key, deref(doc, &v).clone());
            }
        }
        let page = doc.get_dictionary_mut(id)?;
        if let Ok(annots) = page.get(b"Annots") {
            let list = match annots {
                Object::Array(a) => a.clone(),
                Object::Reference(r) => vec![Object::Reference(*r)],
                _ => vec![],
            };
            for a in list {
                if let Object::Reference(r) = a {
                    removed.insert(r);
                }
            }
        }
        let parent = page.get(b"Parent").ok().cloned();
        let rotate = geo.rotate;
        let mut new_page = dictionary! {
            "Type" => "Page",
            "Contents" => content_id,
            "Resources" => res,
            "Rotate" => rotate,
        };
        if let Some(parent) = parent {
            new_page.set("Parent", parent);
        }
        for (k, v) in fresh.into_iter() {
            new_page.set(k, v);
        }
        *page = new_page;
    }
    // An Annots entry that was itself a reference names an array of annotations.
    let arrays: Vec<ObjectId> = removed
        .iter()
        .copied()
        .filter(|r| matches!(doc.get_object(*r), Ok(Object::Array(_))))
        .collect();
    for r in arrays {
        if let Ok(Object::Array(a)) = doc.get_object(r) {
            for o in a.clone() {
                if let Object::Reference(x) = o {
                    removed.insert(x);
                }
            }
        }
    }
    drop_fields(doc, &removed);
    doc.prune_objects();
    Ok(done.len())
}

/// Takes the form fields whose boxes were on the replaced pages out of the form, so their values
/// leave the file too.
fn drop_fields(doc: &mut Document, removed: &HashSet<ObjectId>) {
    let Some(form_id) = doc.catalog().ok().and_then(|c| c.get(b"AcroForm").ok().cloned()) else {
        return;
    };
    let fields = match &form_id {
        Object::Reference(r) => doc.get_dictionary(*r).ok().and_then(|d| d.get(b"Fields").ok().cloned()),
        Object::Dictionary(d) => d.get(b"Fields").ok().cloned(),
        _ => None,
    };
    let Some(Object::Array(list)) = fields.map(|f| deref(doc, &f).clone()) else {
        return;
    };
    let kept: Vec<Object> = list.into_iter().filter(|f| keep_field(doc, f, removed)).collect();
    match form_id {
        Object::Reference(r) => {
            if let Ok(d) = doc.get_dictionary_mut(r) {
                d.set("Fields", Object::Array(kept));
            }
        }
        Object::Dictionary(mut d) => {
            d.set("Fields", Object::Array(kept));
            if let Ok(c) = doc.catalog_mut() {
                c.set("AcroForm", Object::Dictionary(d));
            }
        }
        _ => {}
    }
}

/// Whether a field still has a box on a page that wasn't replaced; its list of kids is trimmed to
/// those that do.
fn keep_field(doc: &mut Document, field: &Object, removed: &HashSet<ObjectId>) -> bool {
    let Object::Reference(id) = field else { return true };
    if removed.contains(id) {
        return false;
    }
    let kids = match doc.get_dictionary(*id).ok().and_then(|d| d.get(b"Kids").ok().cloned()) {
        Some(k) => deref(doc, &k).as_array().cloned().unwrap_or_default(),
        None => return true,
    };
    let kept: Vec<Object> = kids.into_iter().filter(|k| keep_field(doc, k, removed)).collect();
    let any = !kept.is_empty();
    if let Ok(d) = doc.get_dictionary_mut(*id) {
        d.set("Kids", Object::Array(kept));
    }
    any
}
