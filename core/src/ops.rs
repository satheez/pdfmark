//! Every job the apps can ask for, as one JSON request: {"op": "merge", …}. The answer is JSON too,
//! always with "ok". See docs/ENGINE.md for each request and answer.

use std::collections::BTreeMap;
use std::path::Path;

use serde::Deserialize;
use serde_json::{json, Value};

use crate::assemble::{all_pages, assemble, numbered_pages, PageSpec};
use crate::error::{Error, Result};
use crate::images::Layout;
use crate::io::{self, Packing};
use crate::page::{page_ids, Geometry};
use crate::ranges;

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Source {
    pub path: String,
    #[serde(default)]
    pub password: Option<String>,
    /// "pdf" or "image"; worked out from the file when missing.
    #[serde(default)]
    pub kind: Option<String>,
    /// Pages to take, as typed ("1-3, 5"); all when missing.
    #[serde(default)]
    pub pages: Option<String>,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum SplitMode {
    /// One file per range typed: "1-3, 4-6" makes two files.
    Ranges,
    /// One file per `every` pages.
    Every,
    /// One file per page.
    Each,
    /// The chosen pages together in one file.
    Extract,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct OrganisePage {
    /// Index into sources; missing for a blank page.
    #[serde(default)]
    pub source: Option<usize>,
    /// Page number in that source, from 1.
    #[serde(default)]
    pub page: u32,
    /// Extra clockwise turn: 0, 90, 180 or 270.
    #[serde(default)]
    pub rotate: i64,
    #[serde(default)]
    pub blank: bool,
    #[serde(default)]
    pub width: Option<f64>,
    #[serde(default)]
    pub height: Option<f64>,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(tag = "op", rename_all = "camelCase", rename_all_fields = "camelCase")]
pub enum Request {
    Version,
    Info {
        path: String,
        #[serde(default)]
        password: Option<String>,
    },
    Text {
        path: String,
        #[serde(default)]
        password: Option<String>,
        /// Page numbers from 1; all when missing.
        #[serde(default)]
        pages: Option<Vec<u32>>,
    },
    /// Finds the pages that contain `query` (letter case and spacing ignored).
    Search {
        path: String,
        #[serde(default)]
        password: Option<String>,
        query: String,
    },
    ParseRanges {
        text: String,
        count: u32,
    },
    Merge {
        inputs: Vec<Source>,
        output: String,
        #[serde(default)]
        layout: Layout,
    },
    Split {
        path: String,
        #[serde(default)]
        password: Option<String>,
        mode: SplitMode,
        #[serde(default)]
        ranges: Option<String>,
        #[serde(default)]
        every: Option<u32>,
        output_dir: String,
        /// File names start with this ("Report" → "Report pages 1-3.pdf").
        base_name: String,
        /// For Extract: the one output file.
        #[serde(default)]
        output: Option<String>,
    },
    Organise {
        sources: Vec<Source>,
        pages: Vec<OrganisePage>,
        output: String,
        #[serde(default)]
        replace_original: bool,
    },
    Compress {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        #[serde(default)]
        preset: crate::compress::Preset,
        #[serde(default)]
        target_bytes: Option<u64>,
        #[serde(default)]
        replace_original: bool,
    },
    Stamp {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        items: Vec<crate::stamp::Item>,
        #[serde(default)]
        replace_original: bool,
    },
    FormFields {
        path: String,
        #[serde(default)]
        password: Option<String>,
    },
    FillForm {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        values: BTreeMap<String, Value>,
        #[serde(default)]
        replace_original: bool,
    },
    ImagesToPdf {
        images: Vec<String>,
        output: String,
        #[serde(default)]
        layout: Layout,
    },
    Protect {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        user_password: String,
        #[serde(default)]
        owner_password: Option<String>,
        #[serde(default)]
        replace_original: bool,
    },
    Unprotect {
        path: String,
        password: String,
        output: String,
        #[serde(default)]
        replace_original: bool,
    },
    Watermark {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        #[serde(default)]
        replace_original: bool,
        #[serde(flatten)]
        options: crate::watermark::Watermark,
    },
    PageNumbers {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        #[serde(default)]
        replace_original: bool,
        #[serde(flatten)]
        options: crate::watermark::PageNumbers,
    },
    Crop {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        #[serde(default)]
        replace_original: bool,
        #[serde(flatten)]
        options: crate::crop::Crop,
    },
    /// The text of the pages as a Word document ("docx") or plain text ("txt").
    ExportText {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        format: String,
        #[serde(default)]
        pages: Option<String>,
    },
    Annotate {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        items: Vec<crate::annotate::Annotation>,
        #[serde(default)]
        replace_original: bool,
    },
    /// Recognised words, as invisible text over a scanned page.
    AddTextLayer {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        pages: Vec<crate::ocr::PageWords>,
        #[serde(default)]
        replace_original: bool,
    },
    Redact {
        path: String,
        #[serde(default)]
        password: Option<String>,
        output: String,
        pages: Vec<crate::redact::RedactedPage>,
        #[serde(default)]
        replace_original: bool,
    },
}

const IMAGE_EXTENSIONS: &[&str] = &["jpg", "jpeg", "png", "webp", "tif", "tiff", "bmp", "gif"];

pub fn is_image_path(p: &str) -> bool {
    Path::new(p)
        .extension()
        .map(|e| IMAGE_EXTENSIONS.contains(&e.to_string_lossy().to_lowercase().as_str()))
        .unwrap_or(false)
}

fn pw(p: &Option<String>) -> Option<&str> {
    p.as_deref().filter(|s| !s.is_empty())
}

fn saved(output: &str, bytes: u64, pages: usize, decrypted: bool) -> Value {
    json!({ "ok": true, "output": output, "bytes": bytes, "pages": pages, "passwordRemoved": decrypted })
}

fn file_size(p: &str) -> u64 {
    std::fs::metadata(p).map(|m| m.len()).unwrap_or(0)
}

/// Info about a PDF: pages, their shown sizes, whether it needs a password, title, and form.
pub fn info(path: &str, password: Option<&str>) -> Result<Value> {
    let bytes = io::read_bytes(path)?;
    let doc = match io::open_bytes(&bytes, password, path) {
        Ok(d) => d,
        Err(e) if e.code == "needsPassword" => {
            return Ok(json!({ "ok": true, "needsPassword": true, "bytes": bytes.len() }));
        }
        Err(e) => return Err(e),
    };
    let sizes: Vec<Value> = page_ids(&doc)
        .into_iter()
        .map(|id| {
            let g = Geometry::of(&doc, id);
            let (w, h) = g.shown_size();
            json!([round2(w), round2(h), g.rotate])
        })
        .collect();
    let title = doc
        .trailer
        .get(b"Info")
        .ok()
        .and_then(|i| crate::page::deref(&doc, i).as_dict().ok())
        .and_then(|d| d.get(b"Title").ok())
        .and_then(|t| t.as_str().ok())
        .map(crate::forms::text_of)
        .unwrap_or_default();
    let fields = crate::forms::list(&doc).len();
    Ok(json!({
        "ok": true,
        "needsPassword": false,
        "encrypted": doc.was_encrypted(),
        "pages": sizes.len(),
        "pageSizes": sizes,
        "title": title,
        "formFields": fields,
        "pdfVersion": doc.version,
        "bytes": bytes.len(),
    }))
}

fn round2(v: f64) -> f64 {
    (v * 100.0).round() / 100.0
}

/// Text of each page; pages that can't be read give "".
pub fn page_texts(doc: &lopdf::Document, pages: Option<&[u32]>) -> Vec<(u32, String)> {
    let all: Vec<u32> = doc.get_pages().keys().copied().collect();
    let wanted: Vec<u32> = match pages {
        Some(p) => p.iter().copied().filter(|n| all.contains(n)).collect(),
        None => all,
    };
    wanted
        .into_iter()
        .map(|n| {
            let t = doc.extract_text_with_limit(&[n], 64 << 20).unwrap_or_default();
            (n, t)
        })
        .collect()
}

fn fold(s: &str) -> String {
    s.split_whitespace().collect::<Vec<_>>().join(" ").to_lowercase()
}

/// A short piece of text around the first match, for the search list.
fn snippet(text: &str, query: &str) -> String {
    let flat = text.split_whitespace().collect::<Vec<_>>().join(" ");
    let lower = flat.to_lowercase();
    let Some(at) = lower.find(&fold(query)) else { return String::new() };
    let chars: Vec<char> = flat.chars().collect();
    let start_char = lower[..at].chars().count();
    let from = start_char.saturating_sub(40);
    let to = (start_char + query.chars().count() + 40).min(chars.len());
    let mut s: String = chars[from..to].iter().collect();
    if from > 0 {
        s = format!("…{s}");
    }
    if to < chars.len() {
        s.push('…');
    }
    s
}

fn split_name(base: &str, label: &str) -> String {
    let base = base.trim();
    let base = if base.is_empty() { "Document" } else { base };
    format!("{base} {label}.pdf")
}

fn load_sources(sources: &[Source]) -> Result<(Vec<lopdf::Document>, Vec<Option<usize>>, bool)> {
    let mut docs = Vec::new();
    let mut index = Vec::new();
    let mut decrypted = false;
    for s in sources {
        let image = match s.kind.as_deref() {
            Some("image") => true,
            Some("pdf") => false,
            _ => is_image_path(&s.path),
        };
        if image {
            index.push(None);
            continue;
        }
        let doc = io::open(&s.path, pw(&s.password))?;
        decrypted |= doc.was_encrypted();
        index.push(Some(docs.len()));
        docs.push(doc);
    }
    Ok((docs, index, decrypted))
}

pub fn run(req: Request) -> Result<Value> {
    match req {
        Request::Version => Ok(crate::about()),
        Request::Info { path, password } => info(&path, pw(&password)),
        Request::Text { path, password, pages } => {
            let doc = io::open(&path, pw(&password))?;
            let texts: Vec<Value> = page_texts(&doc, pages.as_deref())
                .into_iter()
                .map(|(n, t)| json!({"page": n, "text": t}))
                .collect();
            Ok(json!({ "ok": true, "pages": texts }))
        }
        Request::Search { path, password, query } => {
            let q = fold(&query);
            if q.is_empty() {
                return Ok(json!({ "ok": true, "matches": [] }));
            }
            let doc = io::open(&path, pw(&password))?;
            let matches: Vec<Value> = page_texts(&doc, None)
                .into_iter()
                .filter(|(_, t)| fold(t).contains(&q))
                .map(|(n, t)| json!({ "page": n, "snippet": snippet(&t, &query), "count": fold(&t).matches(&q).count() }))
                .collect();
            Ok(json!({ "ok": true, "matches": matches }))
        }
        Request::ParseRanges { text, count } => {
            let r = ranges::parse(&text, count)?;
            let pages = ranges::pages(&r);
            Ok(json!({ "ok": true, "ranges": r, "pages": pages.len(), "described": ranges::describe(&pages) }))
        }
        Request::Merge { inputs, output, layout } => {
            if inputs.is_empty() {
                return Err(Error::request("nothing to merge"));
            }
            let paths: Vec<&str> = inputs.iter().map(|s| s.path.as_str()).collect();
            io::check_output(&output, &paths, false)?;
            let (docs, index, decrypted) = load_sources(&inputs)?;
            let mut specs = Vec::new();
            for (s, i) in inputs.iter().zip(&index) {
                match i {
                    None => specs.push(PageSpec::Image {
                        path: s.path.clone(),
                        layout,
                    }),
                    Some(i) => {
                        let doc = &docs[*i];
                        match s.pages.as_deref().filter(|p| !p.trim().is_empty()) {
                            None => specs.extend(all_pages(doc, *i)),
                            Some(text) => {
                                let r = ranges::parse(text, doc.get_pages().len() as u32)?;
                                specs.extend(numbered_pages(doc, *i, &ranges::pages(&r))?);
                            }
                        }
                    }
                }
            }
            let mut out = assemble(&docs, &specs)?;
            let bytes = io::save(&mut out, &output, Packing::Plain)?;
            Ok(saved(&output, bytes, specs.len(), decrypted))
        }
        Request::Split {
            path,
            password,
            mode,
            ranges: typed,
            every,
            output_dir,
            base_name,
            output,
        } => {
            let doc = io::open(&path, pw(&password))?;
            let count = doc.get_pages().len() as u32;
            let docs = [doc];
            let groups: Vec<(String, Vec<u32>)> = match mode {
                SplitMode::Ranges => {
                    let r = ranges::parse(typed.as_deref().unwrap_or(""), count)?;
                    r.iter().map(|&(a, b)| (label(a, b), (a..=b).collect())).collect()
                }
                SplitMode::Every => ranges::every(count, every.unwrap_or(1))?
                    .iter()
                    .map(|&(a, b)| (label(a, b), (a..=b).collect()))
                    .collect(),
                SplitMode::Each => (1..=count).map(|p| (label(p, p), vec![p])).collect(),
                SplitMode::Extract => {
                    let r = ranges::parse(typed.as_deref().unwrap_or(""), count)?;
                    let pages = ranges::pages(&r);
                    vec![(format!("pages {}", ranges::describe(&pages)), pages)]
                }
            };
            let mut outputs = Vec::new();
            for (name, pages) in groups {
                let target = match (&mode, &output) {
                    (SplitMode::Extract, Some(o)) if !o.trim().is_empty() => o.clone(),
                    _ => Path::new(&output_dir)
                        .join(split_name(&base_name, &name))
                        .to_string_lossy()
                        .into_owned(),
                };
                io::check_output(&target, &[path.as_str()], false)?;
                let specs = numbered_pages(&docs[0], 0, &pages)?;
                let mut out = assemble(&docs, &specs)?;
                let bytes = io::save(&mut out, &target, Packing::Plain)?;
                outputs.push(json!({ "path": target, "pages": pages.len(), "bytes": bytes }));
            }
            Ok(json!({ "ok": true, "outputs": outputs, "passwordRemoved": docs[0].was_encrypted() }))
        }
        Request::Organise {
            sources,
            pages,
            output,
            replace_original,
        } => {
            let paths: Vec<&str> = sources.iter().map(|s| s.path.as_str()).collect();
            io::check_output(&output, &paths, replace_original)?;
            let (docs, index, decrypted) = load_sources(&sources)?;
            let mut specs = Vec::new();
            for p in &pages {
                if p.blank || p.source.is_none() {
                    let (w, h) = (p.width.unwrap_or(crate::page::A4[0]), p.height.unwrap_or(crate::page::A4[1]));
                    specs.push(PageSpec::Blank { width: w, height: h });
                    continue;
                }
                let s = p.source.unwrap();
                match index.get(s) {
                    Some(Some(i)) => {
                        let id = crate::page::page_id(&docs[*i], p.page)?;
                        specs.push(PageSpec::Source {
                            src: *i,
                            page: id,
                            rotate: p.rotate,
                        });
                    }
                    Some(None) => specs.push(PageSpec::Image {
                        path: sources[s].path.clone(),
                        layout: Layout::default(),
                    }),
                    None => return Err(Error::request(format!("source {s} doesn't exist"))),
                }
            }
            let mut out = assemble(&docs, &specs)?;
            let bytes = io::save(&mut out, &output, Packing::Plain)?;
            Ok(saved(&output, bytes, specs.len(), decrypted))
        }
        Request::Compress {
            path,
            password,
            output,
            preset,
            target_bytes,
            replace_original,
        } => {
            io::check_output(&output, &[path.as_str()], replace_original)?;
            let original = io::read_bytes(&path)?;
            let doc = io::open_bytes(&original, pw(&password), &path)?;
            let decrypted = doc.was_encrypted();
            let (outcome, fits) = crate::compress::compress(&doc, &original, preset, target_bytes)?;
            // A locked original that didn't shrink is still saved without its password, so the
            // answer is honest about it.
            let bytes = if decrypted && outcome.bytes == original {
                let mut d = doc.clone();
                io::to_bytes(&mut d, Packing::Tight)?
            } else {
                outcome.bytes
            };
            let written = io::write_atomic(&output, &bytes)?;
            Ok(json!({
                "ok": true,
                "output": output,
                "inputBytes": original.len(),
                "bytes": written,
                "fits": fits,
                "level": crate::compress::LADDER[outcome.step],
                "imagesChanged": outcome.images_changed,
                "imagesSeen": outcome.images_seen,
                "passwordRemoved": decrypted,
            }))
        }
        Request::Stamp {
            path,
            password,
            output,
            items,
            replace_original,
        } => {
            io::check_output(&output, &[path.as_str()], replace_original)?;
            let mut doc = io::open(&path, pw(&password))?;
            let placed = crate::stamp::stamp(&mut doc, &items)?;
            let decrypted = doc.was_encrypted();
            let bytes = io::save(&mut doc, &output, Packing::Plain)?;
            Ok(json!({ "ok": true, "output": output, "bytes": bytes, "placed": placed, "passwordRemoved": decrypted }))
        }
        Request::FormFields { path, password } => {
            let doc = io::open(&path, pw(&password))?;
            Ok(json!({ "ok": true, "fields": crate::forms::list(&doc) }))
        }
        Request::FillForm {
            path,
            password,
            output,
            values,
            replace_original,
        } => {
            io::check_output(&output, &[path.as_str()], replace_original)?;
            let mut doc = io::open(&path, pw(&password))?;
            let filled = crate::forms::fill(&mut doc, &values)?;
            let decrypted = doc.was_encrypted();
            let bytes = io::save(&mut doc, &output, Packing::Plain)?;
            Ok(json!({ "ok": true, "output": output, "bytes": bytes, "filled": filled, "passwordRemoved": decrypted }))
        }
        Request::ImagesToPdf { images, output, layout } => {
            if images.is_empty() {
                return Err(Error::request("no pictures"));
            }
            let paths: Vec<&str> = images.iter().map(String::as_str).collect();
            io::check_output(&output, &paths, false)?;
            let specs: Vec<PageSpec> = images.iter().map(|p| PageSpec::Image { path: p.clone(), layout }).collect();
            let mut out = assemble(&[], &specs)?;
            let bytes = io::save(&mut out, &output, Packing::Plain)?;
            Ok(saved(&output, bytes, specs.len(), false))
        }
        Request::Protect {
            path,
            password,
            output,
            user_password,
            owner_password,
            replace_original,
        } => {
            io::check_output(&output, &[path.as_str()], replace_original)?;
            let mut doc = io::open(&path, pw(&password))?;
            if doc.was_encrypted() {
                // Re-locking starts from the opened copy, so the new password replaces the old one.
                doc.trailer.remove(b"Encrypt");
            }
            crate::protect::protect(&mut doc, &user_password, owner_password.as_deref())?;
            let bytes = io::save(&mut doc, &output, Packing::Plain)?;
            Ok(json!({ "ok": true, "output": output, "bytes": bytes }))
        }
        Request::Unprotect {
            path,
            password,
            output,
            replace_original,
        } => {
            io::check_output(&output, &[path.as_str()], replace_original)?;
            let mut doc = io::open(&path, Some(&password))?;
            if !doc.was_encrypted() {
                return Err(Error::new("notProtected", path));
            }
            doc.trailer.remove(b"Encrypt");
            let bytes = io::save(&mut doc, &output, Packing::Plain)?;
            Ok(json!({ "ok": true, "output": output, "bytes": bytes, "inputBytes": file_size(&path) }))
        }
        Request::Watermark {
            path,
            password,
            output,
            replace_original,
            options,
        } => edit(&path, &password, &output, replace_original, |doc| {
            crate::watermark::watermark(doc, &options)
        }),
        Request::PageNumbers {
            path,
            password,
            output,
            replace_original,
            options,
        } => edit(&path, &password, &output, replace_original, |doc| {
            crate::watermark::page_numbers(doc, &options)
        }),
        Request::Crop {
            path,
            password,
            output,
            replace_original,
            options,
        } => edit(&path, &password, &output, replace_original, |doc| crate::crop::crop(doc, &options)),
        Request::Annotate {
            path,
            password,
            output,
            items,
            replace_original,
        } => edit(&path, &password, &output, replace_original, |doc| {
            crate::annotate::annotate(doc, &items)
        }),
        Request::AddTextLayer {
            path,
            password,
            output,
            pages,
            replace_original,
        } => edit(&path, &password, &output, replace_original, |doc| {
            crate::ocr::add_text_layer(doc, &pages)
        }),
        Request::Redact {
            path,
            password,
            output,
            pages,
            replace_original,
        } => edit(&path, &password, &output, replace_original, |doc| {
            crate::redact::redact(doc, &pages)
        }),
        Request::ExportText {
            path,
            password,
            output,
            format,
            pages,
        } => {
            io::check_output(&output, &[path.as_str()], false)?;
            let doc = io::open(&path, pw(&password))?;
            let chosen = crate::draw::chosen_pages(&doc, pages.as_deref())?;
            let bytes = crate::export::export(&doc, &chosen, &format)?;
            let written = io::write_atomic(&output, &bytes)?;
            Ok(json!({ "ok": true, "output": output, "bytes": written, "pages": chosen.len(), "passwordRemoved": doc.was_encrypted() }))
        }
    }
}

/// Opens a PDF, changes it, and saves the result as a new file. `change` returns how many pages
/// or items it changed.
fn edit(
    path: &str,
    password: &Option<String>,
    output: &str,
    replace_original: bool,
    change: impl FnOnce(&mut lopdf::Document) -> Result<usize>,
) -> Result<Value> {
    io::check_output(output, &[path], replace_original)?;
    let mut doc = io::open(path, pw(password))?;
    let changed = change(&mut doc)?;
    let decrypted = doc.was_encrypted();
    let bytes = io::save(&mut doc, output, Packing::Plain)?;
    Ok(json!({ "ok": true, "output": output, "bytes": bytes, "changed": changed, "passwordRemoved": decrypted }))
}

fn label(a: u32, b: u32) -> String {
    if a == b {
        format!("page {a}")
    } else {
        format!("pages {a}-{b}")
    }
}

/// Runs a JSON request and returns the JSON answer; failures become {"ok":false,"error":code}.
pub fn run_json(text: &str) -> Value {
    let result = serde_json::from_str::<Request>(text)
        .map_err(|e| Error::request(e.to_string()))
        .and_then(run);
    match result {
        Ok(v) => v,
        Err(e) => json!({ "ok": false, "error": e.code, "detail": e.detail }),
    }
}
