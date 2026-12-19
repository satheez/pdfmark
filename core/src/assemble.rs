//! Builds a new PDF from pages of other PDFs, blank pages and pictures. Merge, split, extract and
//! organise all come down to this. Each page is copied with everything it uses (fonts, pictures,
//! links, form fields), and objects shared between pages of the same source are copied once.

use std::collections::{HashMap, HashSet};

use lopdf::{dictionary, Dictionary, Document, Object, ObjectId};

use crate::error::{Error, Result};
use crate::page::{inherited, normal_rotation};

/// One page of the new document.
#[derive(Debug, Clone)]
pub enum PageSpec {
    /// Page `page` (an id in `sources[src]`), turned by `rotate` degrees clockwise more.
    Source { src: usize, page: ObjectId, rotate: i64 },
    /// An empty page of this size in points.
    Blank { width: f64, height: f64 },
    /// A picture on a page of its own.
    Image { path: String, layout: crate::images::Layout },
}

struct Assembler<'a> {
    sources: &'a [Document],
    out: Document,
    pages_id: ObjectId,
    maps: Vec<HashMap<ObjectId, ObjectId>>,
    /// Where each source page went (its first copy, when a page is used twice).
    first: HashMap<(usize, ObjectId), ObjectId>,
    queue: Vec<(usize, ObjectId, ObjectId)>,
    field_roots: Vec<(usize, ObjectId)>,
}

fn is_page_tree_node(d: &Dictionary) -> bool {
    d.has_type(b"Page") || d.has_type(b"Pages") || d.has_type(b"Catalog") || d.has_type(b"Outlines")
}

impl<'a> Assembler<'a> {
    fn map_ref(&mut self, src: usize, id: ObjectId) -> Object {
        if let Some(new) = self.first.get(&(src, id)) {
            return Object::Reference(*new);
        }
        if let Some(new) = self.maps[src].get(&id) {
            return Object::Reference(*new);
        }
        match self.sources[src].get_object(id) {
            Ok(Object::Dictionary(d)) if is_page_tree_node(d) => Object::Null,
            Ok(_) => {
                let new = self.out.new_object_id();
                self.maps[src].insert(id, new);
                self.queue.push((src, id, new));
                Object::Reference(new)
            }
            Err(_) => Object::Null,
        }
    }

    fn rewrite(&mut self, src: usize, obj: &Object) -> Object {
        match obj {
            Object::Reference(id) => self.map_ref(src, *id),
            Object::Array(a) => Object::Array(a.iter().map(|o| self.rewrite(src, o)).collect()),
            Object::Dictionary(d) => Object::Dictionary(self.rewrite_dict(src, d)),
            Object::Stream(s) => {
                let mut s = s.clone();
                s.dict = self.rewrite_dict(src, &s.dict);
                Object::Stream(s)
            }
            other => other.clone(),
        }
    }

    fn rewrite_dict(&mut self, src: usize, d: &Dictionary) -> Dictionary {
        let mut out = Dictionary::new();
        for (k, v) in d.iter() {
            out.set(k.clone(), self.rewrite(src, v));
        }
        out
    }

    fn drain(&mut self) {
        while let Some((src, old, new)) = self.queue.pop() {
            let obj = match self.sources[src].get_object(old) {
                Ok(o) => o.clone(),
                Err(_) => Object::Null,
            };
            let copied = self.rewrite(src, &obj);
            self.out.objects.insert(new, copied);
        }
    }

    fn copy_page(&mut self, src: usize, page: ObjectId, new_id: ObjectId, rotate: i64) -> Result<()> {
        let doc = &self.sources[src];
        let mut dict = doc.get_dictionary(page).map_err(|e| Error::damaged(e.to_string()))?.clone();
        for key in [b"MediaBox".as_slice(), b"CropBox", b"Resources", b"Rotate"] {
            if !dict.has(key) {
                if let Some(v) = inherited(doc, page, key) {
                    dict.set(key, v);
                }
            }
        }
        if !dict.has(b"MediaBox") {
            dict.set(
                "MediaBox",
                vec![0.into(), 0.into(), crate::page::A4[0].into(), crate::page::A4[1].into()],
            );
        }
        dict.remove(b"Parent");
        // Article beads point into the source's thread list, which isn't copied.
        dict.remove(b"B");
        let current = crate::page::Geometry::of(doc, page).rotate;
        let widgets = widget_roots(doc, &dict);
        let mut dict = self.rewrite_dict(src, &dict);
        dict.set("Parent", self.pages_id);
        dict.set("Rotate", normal_rotation(current + rotate));
        self.out.objects.insert(new_id, Object::Dictionary(dict));
        for root in widgets {
            self.field_roots.push((src, root));
        }
        Ok(())
    }

    fn acro_form(&mut self) -> Option<Dictionary> {
        if self.field_roots.is_empty() {
            return None;
        }
        let roots = std::mem::take(&mut self.field_roots);
        let mut seen = HashSet::new();
        let mut fields = Vec::new();
        let mut form = Dictionary::new();
        for (src, root) in roots {
            if !seen.insert((src, root)) {
                continue;
            }
            let r = self.map_ref(src, root);
            if !matches!(r, Object::Null) {
                fields.push(r);
            }
            // Default font and look of fields, from the first source that has them.
            if let Some(source_form) = acro_form_of(&self.sources[src]) {
                for key in [b"DA".as_slice(), b"DR", b"NeedAppearances", b"Q"] {
                    if !form.has(key) {
                        if let Ok(v) = source_form.get(key) {
                            let v = v.clone();
                            let v = self.rewrite(src, &v);
                            form.set(key, v);
                        }
                    }
                }
            }
        }
        form.set("Fields", Object::Array(fields));
        Some(form)
    }
}

/// The document's form dictionary, if it has one.
pub fn acro_form_of(doc: &Document) -> Option<Dictionary> {
    let catalog = doc.catalog().ok()?;
    let form = catalog.get(b"AcroForm").ok()?;
    crate::page::deref(doc, form).as_dict().ok().cloned()
}

/// The top-level form fields behind the page's widgets.
fn widget_roots(doc: &Document, page: &Dictionary) -> Vec<ObjectId> {
    let annots = match page.get(b"Annots") {
        Ok(a) => crate::page::deref(doc, a).as_array().cloned().unwrap_or_default(),
        Err(_) => return vec![],
    };
    let mut roots = Vec::new();
    for a in annots {
        let Ok(id) = a.as_reference() else { continue };
        let Ok(d) = doc.get_dictionary(id) else { continue };
        if d.get(b"Subtype").and_then(|s| s.as_name()).ok() != Some(b"Widget".as_slice()) {
            continue;
        }
        let mut current = id;
        for _ in 0..32 {
            match doc
                .get_dictionary(current)
                .ok()
                .and_then(|d| d.get(b"Parent").ok())
                .and_then(|p| p.as_reference().ok())
            {
                Some(parent) => current = parent,
                None => break,
            }
        }
        roots.push(current);
    }
    roots
}

/// Builds the new document. Bookmarks and named links of the sources are not carried over.
pub fn assemble(sources: &[Document], specs: &[PageSpec]) -> Result<Document> {
    if specs.is_empty() {
        return Err(Error::pages("no pages to save"));
    }
    let mut out = Document::with_version("1.7");
    let pages_id = out.new_object_id();
    let mut a = Assembler {
        sources,
        out,
        pages_id,
        maps: vec![HashMap::new(); sources.len()],
        first: HashMap::new(),
        queue: Vec::new(),
        field_roots: Vec::new(),
    };
    // Give every page its new id first, so links and fields that point at a page find it.
    let ids: Vec<ObjectId> = specs.iter().map(|_| a.out.new_object_id()).collect();
    for (spec, id) in specs.iter().zip(&ids) {
        if let PageSpec::Source { src, page, .. } = spec {
            if *src >= sources.len() {
                return Err(Error::request(format!("source {src} doesn't exist")));
            }
            a.first.entry((*src, *page)).or_insert(*id);
        }
    }
    for (spec, id) in specs.iter().zip(&ids) {
        match spec {
            PageSpec::Source { src, page, rotate } => a.copy_page(*src, *page, *id, *rotate)?,
            PageSpec::Blank { width, height } => {
                let w = width.clamp(36.0, 14_400.0);
                let h = height.clamp(36.0, 14_400.0);
                let page = dictionary! {
                    "Type" => "Page",
                    "Parent" => pages_id,
                    "MediaBox" => vec![0.into(), 0.into(), w.into(), h.into()],
                    "Resources" => Dictionary::new(),
                };
                a.out.objects.insert(*id, Object::Dictionary(page));
            }
            PageSpec::Image { path, layout } => {
                crate::images::image_page(&mut a.out, pages_id, *id, path, layout)?;
            }
        }
        a.drain();
    }
    let form = a.acro_form();
    a.drain();
    let mut out = a.out;
    let kids: Vec<Object> = ids.iter().map(|id| Object::Reference(*id)).collect();
    out.objects.insert(
        pages_id,
        Object::Dictionary(dictionary! {
            "Type" => "Pages",
            "Kids" => kids,
            "Count" => ids.len() as i64,
        }),
    );
    let mut catalog = dictionary! {
        "Type" => "Catalog",
        "Pages" => pages_id,
    };
    if let Some(form) = form {
        let form_id = out.add_object(form);
        catalog.set("AcroForm", form_id);
    }
    let catalog_id = out.add_object(catalog);
    out.trailer.set("Root", catalog_id);
    let info = out.add_object(dictionary! {
        "Producer" => Object::string_literal("Pdfmark"),
    });
    out.trailer.set("Info", info);
    Ok(out)
}

/// All pages of one source, in order.
pub fn all_pages(doc: &Document, src: usize) -> Vec<PageSpec> {
    crate::page::page_ids(doc)
        .into_iter()
        .map(|page| PageSpec::Source { src, page, rotate: 0 })
        .collect()
}

/// The given page numbers (from 1) of one source.
pub fn numbered_pages(doc: &Document, src: usize, numbers: &[u32]) -> Result<Vec<PageSpec>> {
    let pages = doc.get_pages();
    numbers
        .iter()
        .map(|n| {
            pages
                .get(n)
                .map(|&page| PageSpec::Source { src, page, rotate: 0 })
                .ok_or_else(|| Error::pages(format!("page {n} is outside 1-{}", pages.len())))
        })
        .collect()
}
