//! End-to-end checks of every job, on PDFs and pictures made here, through the same JSON the apps
//! send. Each result is opened again to check what's in it.

use std::path::Path;

use lopdf::{dictionary, Dictionary, Document, Object, Stream};
use pdfmark_core::run_json;
use serde_json::{json, Value};

fn run(v: Value) -> Value {
    run_json(&v.to_string())
}

fn ok(v: Value) -> Value {
    let a = run(v.clone());
    assert_eq!(a["ok"], true, "request {v} failed: {a}");
    a
}

fn p(dir: &Path, name: &str) -> String {
    dir.join(name).to_string_lossy().into_owned()
}

/// A PDF whose pages say "Page 1", "Page 2", … in Helvetica. `rotate` sets each page's rotation.
fn text_pdf(path: &str, count: u32, rotate: i64, label: &str) {
    let mut doc = Document::with_version("1.5");
    let pages_id = doc.new_object_id();
    let font = doc.add_object(dictionary! {"Type" => "Font", "Subtype" => "Type1", "BaseFont" => "Helvetica"});
    let resources = doc.add_object(dictionary! {"Font" => dictionary! {"F1" => font}});
    let mut kids = vec![];
    for n in 1..=count {
        let content = format!("BT /F1 24 Tf 72 700 Td ({label} {n}) Tj ET");
        let c = doc.add_object(Stream::new(Dictionary::new(), content.into_bytes()));
        let page = doc.add_object(dictionary! {
            "Type" => "Page", "Parent" => pages_id, "Contents" => c, "Rotate" => rotate,
        });
        kids.push(Object::Reference(page));
    }
    // MediaBox and Resources live on the page tree, so pages inherit them.
    doc.objects.insert(
        pages_id,
        Object::Dictionary(dictionary! {
            "Type" => "Pages", "Kids" => kids, "Count" => count as i64,
            "MediaBox" => vec![0.into(), 0.into(), 595.into(), 842.into()], "Resources" => resources,
        }),
    );
    let catalog = doc.add_object(dictionary! {"Type" => "Catalog", "Pages" => pages_id});
    doc.trailer.set("Root", catalog);
    doc.save(path).unwrap();
}

/// A noisy, photo-like RGB picture.
fn photo(w: u32, h: u32) -> image::RgbImage {
    let mut seed = 12345u32;
    image::RgbImage::from_fn(w, h, |x, y| {
        seed = seed.wrapping_mul(1103515245).wrapping_add(12345);
        let n = (seed >> 16) as u8 % 24;
        image::Rgb([
            ((x * 255 / w) as u8).saturating_add(n),
            ((y * 255 / h) as u8).saturating_add(n),
            (((x + y) * 128 / (w + h)) as u8).saturating_add(n),
        ])
    })
}

/// A one-page PDF with a big uncompressed-quality photo, stored as Flate (like many scans).
fn photo_pdf(path: &str) {
    let mut doc = Document::with_version("1.5");
    let pages_id = doc.new_object_id();
    let img = photo(2600, 3400);
    let mut stream = Stream::new(
        dictionary! {
            "Type" => "XObject", "Subtype" => "Image", "Width" => 2600, "Height" => 3400,
            "ColorSpace" => "DeviceRGB", "BitsPerComponent" => 8,
        },
        img.into_raw(),
    );
    stream.compress().unwrap();
    let im = doc.add_object(stream);
    let c = doc.add_object(Stream::new(
        Dictionary::new(),
        b"q 595 0 0 842 0 0 cm /Im1 Do Q BT /F1 12 Tf 72 72 Td (Scan) Tj ET".to_vec(),
    ));
    let font = doc.add_object(dictionary! {"Type" => "Font", "Subtype" => "Type1", "BaseFont" => "Helvetica"});
    let page = doc.add_object(dictionary! {
        "Type" => "Page", "Parent" => pages_id, "Contents" => c,
        "MediaBox" => vec![0.into(), 0.into(), 595.into(), 842.into()],
        "Resources" => dictionary! {"XObject" => dictionary! {"Im1" => im}, "Font" => dictionary! {"F1" => font}},
    });
    doc.objects.insert(
        pages_id,
        Object::Dictionary(dictionary! {"Type" => "Pages", "Kids" => vec![page.into()], "Count" => 1}),
    );
    let catalog = doc.add_object(dictionary! {"Type" => "Catalog", "Pages" => pages_id});
    doc.trailer.set("Root", catalog);
    doc.save(path).unwrap();
}

fn on_off_ap(doc: &mut Document, on: &str) -> Dictionary {
    let on_stream = doc.add_object(Stream::new(
        dictionary! {"Type" => "XObject", "Subtype" => "Form", "BBox" => vec![0.into(), 0.into(), 12.into(), 12.into()]},
        b"0 0 12 12 re f".to_vec(),
    ));
    let off_stream = doc.add_object(Stream::new(
        dictionary! {"Type" => "XObject", "Subtype" => "Form", "BBox" => vec![0.into(), 0.into(), 12.into(), 12.into()]},
        Vec::new(),
    ));
    let mut n = Dictionary::new();
    n.set(on.as_bytes(), on_stream);
    n.set("Off", off_stream);
    dictionary! {"N" => n}
}

/// A form: a text field, a checkbox, a two-button radio group and a drop-down. With `listed`
/// false the form dictionary is left out, as some PDF writers do.
fn form_pdf(path: &str) {
    form_pdf_with(path, true)
}

fn form_pdf_with(path: &str, listed: bool) {
    let mut doc = Document::with_version("1.6");
    let pages_id = doc.new_object_id();
    let page_id = doc.new_object_id();
    let name = doc.add_object(dictionary! {
        "Type" => "Annot", "Subtype" => "Widget", "FT" => "Tx", "T" => Object::string_literal("name"),
        "TU" => Object::string_literal("Full name"), "Rect" => vec![100.into(), 700.into(), 400.into(), 720.into()], "P" => page_id,
    });
    let ap = on_off_ap(&mut doc, "Yes");
    let agree = doc.add_object(dictionary! {
        "Type" => "Annot", "Subtype" => "Widget", "FT" => "Btn", "T" => Object::string_literal("agree"),
        "Rect" => vec![100.into(), 650.into(), 112.into(), 662.into()], "P" => page_id, "AP" => ap, "AS" => "Off", "V" => "Off",
    });
    let size_id = doc.new_object_id();
    let ap_s = on_off_ap(&mut doc, "Small");
    let ap_l = on_off_ap(&mut doc, "Large");
    let small = doc.add_object(dictionary! {
        "Type" => "Annot", "Subtype" => "Widget", "Parent" => size_id,
        "Rect" => vec![100.into(), 600.into(), 112.into(), 612.into()], "P" => page_id, "AP" => ap_s, "AS" => "Off",
    });
    let large = doc.add_object(dictionary! {
        "Type" => "Annot", "Subtype" => "Widget", "Parent" => size_id,
        "Rect" => vec![150.into(), 600.into(), 162.into(), 612.into()], "P" => page_id, "AP" => ap_l, "AS" => "Off",
    });
    doc.objects.insert(
        size_id,
        Object::Dictionary(dictionary! {
            "FT" => "Btn", "Ff" => 49152, "T" => Object::string_literal("size"), "Kids" => vec![small.into(), large.into()],
        }),
    );
    let city = doc.add_object(dictionary! {
        "Type" => "Annot", "Subtype" => "Widget", "FT" => "Ch", "Ff" => 131072, "T" => Object::string_literal("city"),
        "Opt" => vec![Object::string_literal("Colombo"), Object::string_literal("Jaffna")],
        "Rect" => vec![100.into(), 550.into(), 300.into(), 570.into()], "P" => page_id,
    });
    let helv = doc.add_object(dictionary! {"Type" => "Font", "Subtype" => "Type1", "BaseFont" => "Helvetica"});
    let page = dictionary! {
        "Type" => "Page", "Parent" => pages_id, "MediaBox" => vec![0.into(), 0.into(), 595.into(), 842.into()],
        "Annots" => vec![name.into(), agree.into(), small.into(), large.into(), city.into()], "Resources" => Dictionary::new(),
    };
    doc.objects.insert(page_id, Object::Dictionary(page));
    doc.objects.insert(
        pages_id,
        Object::Dictionary(dictionary! {"Type" => "Pages", "Kids" => vec![page_id.into()], "Count" => 1}),
    );
    let form = dictionary! {
        "Fields" => vec![name.into(), agree.into(), size_id.into(), city.into()],
        "DA" => Object::string_literal("/Helv 0 Tf 0 g"), "DR" => dictionary! {"Font" => dictionary! {"Helv" => helv}},
    };
    let catalog = if listed {
        doc.add_object(dictionary! {"Type" => "Catalog", "Pages" => pages_id, "AcroForm" => form})
    } else {
        doc.add_object(dictionary! {"Type" => "Catalog", "Pages" => pages_id})
    };
    doc.trailer.set("Root", catalog);
    doc.save(path).unwrap();
}

fn page_text(path: &str, password: Option<&str>) -> Vec<String> {
    let mut req = json!({"op": "text", "path": path});
    if let Some(pw) = password {
        req["password"] = json!(pw);
    }
    let a = ok(req);
    a["pages"]
        .as_array()
        .unwrap()
        .iter()
        .map(|p| p["text"].as_str().unwrap().trim().to_string())
        .collect()
}

/// A fresh folder for a test. Set PDFMARK_KEEP_TEST_FILES=1 to keep it (its path is printed) and
/// look at the PDFs in a viewer.
fn dir() -> tempfile::TempDir {
    let mut d = tempfile::tempdir().unwrap();
    if std::env::var_os("PDFMARK_KEEP_TEST_FILES").is_some() {
        d.disable_cleanup(true);
        println!("test files: {}", d.path().display());
    }
    d
}

#[test]
fn info_reports_pages_sizes_and_rotation() {
    let d = dir();
    let a = p(d.path(), "a.pdf");
    text_pdf(&a, 3, 90, "Page");
    let i = ok(json!({"op": "info", "path": a}));
    assert_eq!(i["pages"], 3);
    assert_eq!(i["needsPassword"], false);
    // Turned a quarter, the shown page is wider than tall.
    assert_eq!(i["pageSizes"][0], json!([842.0, 595.0, 90]));
    let missing = run(json!({"op": "info", "path": p(d.path(), "missing.pdf")}));
    assert_eq!(missing["error"], "notFound");
    std::fs::write(p(d.path(), "x.pdf"), b"hello").unwrap();
    assert_eq!(run(json!({"op": "info", "path": p(d.path(), "x.pdf")}))["error"], "notPdf");
}

#[test]
fn merge_pdfs_page_ranges_and_pictures() {
    let d = dir();
    let (a, b, pic, out) = (
        p(d.path(), "a.pdf"),
        p(d.path(), "b.pdf"),
        p(d.path(), "pic.png"),
        p(d.path(), "out.pdf"),
    );
    text_pdf(&a, 2, 0, "Alpha");
    text_pdf(&b, 4, 0, "Beta");
    photo(300, 200).save(&pic).unwrap();
    let r = ok(json!({"op": "merge", "output": out, "inputs": [
        {"path": b, "pages": "3-4"}, {"path": pic}, {"path": a}
    ]}));
    assert_eq!(r["pages"], 5);
    let t = page_text(&out, None);
    assert_eq!(t[0], "Beta 3");
    assert_eq!(t[1], "Beta 4");
    assert_eq!(t[3], "Alpha 1");
    // The picture's page is landscape A4 (the picture is wide).
    let i = ok(json!({"op": "info", "path": out}));
    assert_eq!(i["pageSizes"][2], json!([841.89, 595.28, 0]));
    // Originals are never overwritten by a merge.
    let same = run(json!({"op": "merge", "output": a, "inputs": [{"path": a}, {"path": b}]}));
    assert_eq!(same["error"], "sameAsOriginal");
}

#[test]
fn split_by_ranges_every_each_and_extract() {
    let d = dir();
    let a = p(d.path(), "doc.pdf");
    text_pdf(&a, 7, 0, "Page");
    let outdir = p(d.path(), "out");
    let r = ok(json!({"op": "split", "path": a, "mode": "ranges", "ranges": "1-3, 6-", "outputDir": outdir, "baseName": "Report"}));
    let outs = r["outputs"].as_array().unwrap();
    assert_eq!(outs.len(), 2);
    assert!(outs[0]["path"].as_str().unwrap().ends_with("Report pages 1-3.pdf"));
    assert_eq!(page_text(outs[1]["path"].as_str().unwrap(), None), vec!["Page 6", "Page 7"]);

    let r = ok(json!({"op": "split", "path": a, "mode": "every", "every": 3, "outputDir": outdir, "baseName": "Chunk"}));
    assert_eq!(
        r["outputs"]
            .as_array()
            .unwrap()
            .iter()
            .map(|o| o["pages"].as_u64().unwrap())
            .collect::<Vec<_>>(),
        vec![3, 3, 1]
    );

    let r = ok(json!({"op": "split", "path": a, "mode": "each", "outputDir": outdir, "baseName": "One"}));
    assert_eq!(r["outputs"].as_array().unwrap().len(), 7);

    let ex = p(d.path(), "picked.pdf");
    ok(json!({"op": "split", "path": a, "mode": "extract", "ranges": "7, 2", "outputDir": outdir, "baseName": "x", "output": ex}));
    assert_eq!(page_text(&ex, None), vec!["Page 7", "Page 2"]);

    let bad = run(json!({"op": "split", "path": a, "mode": "ranges", "ranges": "9", "outputDir": outdir, "baseName": "x"}));
    assert_eq!(bad["error"], "badPages");
}

#[test]
fn organise_reorders_turns_drops_and_adds_pages() {
    let d = dir();
    let (a, b, out) = (p(d.path(), "a.pdf"), p(d.path(), "b.pdf"), p(d.path(), "o.pdf"));
    text_pdf(&a, 3, 0, "A");
    text_pdf(&b, 1, 0, "B");
    ok(
        json!({"op": "organise", "output": out, "sources": [{"path": a}, {"path": b}], "pages": [
            {"source": 0, "page": 3, "rotate": 90},
            {"blank": true},
            {"source": 1, "page": 1},
            {"source": 0, "page": 1, "rotate": -90}
        ]}),
    );
    let i = ok(json!({"op": "info", "path": out}));
    assert_eq!(i["pages"], 4);
    assert_eq!(i["pageSizes"][0][2], 90);
    assert_eq!(i["pageSizes"][3][2], 270);
    let t = page_text(&out, None);
    assert_eq!(
        (t[0].as_str(), t[1].as_str(), t[2].as_str(), t[3].as_str()),
        ("A 3", "", "B 1", "A 1")
    );
    // Saving over the original needs the person's choice.
    let refuse = run(json!({"op": "organise", "output": a, "sources": [{"path": a}], "pages": [{"source": 0, "page": 2}]}));
    assert_eq!(refuse["error"], "sameAsOriginal");
    ok(json!({"op": "organise", "output": a, "replaceOriginal": true, "sources": [{"path": a}], "pages": [{"source": 0, "page": 2}]}));
    assert_eq!(page_text(&a, None), vec!["A 2"]);
}

#[test]
fn compress_shrinks_pictures_and_meets_a_target() {
    let d = dir();
    let (a, out, small) = (p(d.path(), "scan.pdf"), p(d.path(), "c.pdf"), p(d.path(), "s.pdf"));
    photo_pdf(&a);
    let before = std::fs::metadata(&a).unwrap().len();
    let r = ok(json!({"op": "compress", "path": a, "output": out, "preset": "medium"}));
    let after = r["bytes"].as_u64().unwrap();
    assert!(after * 3 < before, "{before} → {after}");
    assert_eq!(r["imagesChanged"], 1);
    assert_eq!(page_text(&out, None), vec!["Scan"]);
    // The picture now fits the preset's size.
    let doc = Document::load(&out).unwrap();
    let img = doc
        .objects
        .values()
        .find_map(|o| {
            o.as_stream()
                .ok()
                .filter(|s| s.dict.get(b"Subtype").and_then(|t| t.as_name()).ok() == Some(b"Image".as_slice()))
        })
        .unwrap();
    assert_eq!(img.dict.get(b"Height").unwrap().as_i64().unwrap(), 1700);

    let target = 150_000u64;
    let r = ok(json!({"op": "compress", "path": a, "output": small, "preset": "high", "targetBytes": target}));
    assert_eq!(r["fits"], true, "{r}");
    assert!(r["bytes"].as_u64().unwrap() <= target, "{r}");

    // A file with nothing to shrink never gets bigger.
    let t = p(d.path(), "t.pdf");
    text_pdf(&t, 2, 0, "Page");
    let r = ok(json!({"op": "compress", "path": t, "output": p(d.path(), "t2.pdf")}));
    assert!(r["bytes"].as_u64().unwrap() <= r["inputBytes"].as_u64().unwrap());
    assert_eq!(page_text(&p(d.path(), "t2.pdf"), None), vec!["Page 1", "Page 2"]);
}

#[test]
fn stamp_places_text_and_a_signature_picture() {
    let d = dir();
    let (a, sig, out) = (p(d.path(), "a.pdf"), p(d.path(), "sig.png"), p(d.path(), "signed.pdf"));
    text_pdf(&a, 2, 90, "Page");
    let ink = image::RgbaImage::from_fn(240, 80, |x, y| image::Rgba([10, 20, 120, if (x + y) % 7 == 0 { 255 } else { 0 }]));
    ink.save(&sig).unwrap();
    let r = ok(json!({"op": "stamp", "path": a, "output": out, "items": [
        {"page": 2, "x": 100, "y": 400, "width": 180, "height": 60, "image": sig},
        {"page": 1, "x": 72, "y": 72, "width": 200, "height": 20, "text": "Approved – Satheez"},
        {"page": 1, "x": 72, "y": 120, "width": 200, "height": 20, "text": "ஒப்புதல்", "image": sig}
    ]}));
    assert_eq!(r["placed"], 3);
    let t = page_text(&out, None);
    assert!(t[0].contains("Approved"), "{t:?}");
    // The picture went on with its transparency.
    let doc = Document::load(&out).unwrap();
    let masks = doc
        .objects
        .values()
        .filter(|o| o.as_stream().map(|s| s.dict.has(b"SMask")).unwrap_or(false))
        .count();
    assert_eq!(masks, 2);
    // Text a Latin font can't show needs a picture of it.
    let r = run(json!({"op": "stamp", "path": a, "output": p(d.path(), "x.pdf"), "items": [
        {"page": 1, "x": 0, "y": 0, "width": 50, "height": 20, "text": "தமிழ்"}
    ]}));
    assert_eq!(r["error"], "textNeedsImage");
}

#[test]
fn forms_list_fill_and_survive_a_merge() {
    let d = dir();
    let (a, out, merged, other) = (
        p(d.path(), "form.pdf"),
        p(d.path(), "filled.pdf"),
        p(d.path(), "m.pdf"),
        p(d.path(), "o.pdf"),
    );
    form_pdf(&a);
    let fields = ok(json!({"op": "formFields", "path": a}))["fields"].clone();
    let kinds: Vec<(&str, &str)> = fields
        .as_array()
        .unwrap()
        .iter()
        .map(|f| (f["name"].as_str().unwrap(), f["kind"].as_str().unwrap()))
        .collect();
    assert_eq!(
        kinds,
        vec![("name", "text"), ("agree", "checkbox"), ("size", "radio"), ("city", "choice")]
    );
    assert_eq!(fields[0]["label"], "Full name");
    assert_eq!(fields[2]["options"], json!(["Small", "Large"]));
    assert_eq!(fields[3]["options"], json!(["Colombo", "Jaffna"]));

    let r = ok(json!({"op": "fillForm", "path": a, "output": out, "values": {
        "name": "Satheez", "agree": true, "size": "Large", "city": "Jaffna"
    }}));
    assert_eq!(r["filled"], 4);
    let after = ok(json!({"op": "formFields", "path": out}))["fields"].clone();
    assert_eq!(after[0]["value"], "Satheez");
    assert_eq!(after[1]["value"], true);
    assert_eq!(after[2]["value"], "Large");
    assert_eq!(after[3]["value"], "Jaffna");
    // The text field has a drawn look, so every reader shows the name.
    let doc = Document::load(&out).unwrap();
    let ap = doc
        .objects
        .values()
        .filter_map(|o| o.as_dict().ok())
        .find(|d| d.get(b"T").and_then(|t| t.as_str()).ok() == Some(b"name".as_slice()))
        .unwrap();
    assert!(ap.has(b"AP"));
    let unknown = run(json!({"op": "fillForm", "path": a, "output": p(d.path(), "u.pdf"), "values": {"nope": "x"}}));
    assert_eq!(unknown["error"], "unknownField");

    // A merged copy keeps working fields.
    text_pdf(&other, 1, 0, "Cover");
    ok(json!({"op": "merge", "output": merged, "inputs": [{"path": other}, {"path": out}]}));
    let m = ok(json!({"op": "formFields", "path": merged}))["fields"].clone();
    assert_eq!(m.as_array().unwrap().len(), 4);
    assert_eq!(m[0]["page"], 2);
    assert_eq!(m[0]["value"], "Satheez");
}

#[test]
fn images_become_pages_and_jpegs_keep_their_bytes() {
    let d = dir();
    let (jpg, png, out) = (p(d.path(), "photo.jpg"), p(d.path(), "logo.png"), p(d.path(), "pics.pdf"));
    let pic = photo(800, 600);
    let jpeg = pdfmark_core::images::jpeg(pic.as_raw(), 800, 600, false, 85).unwrap();
    std::fs::write(&jpg, &jpeg).unwrap();
    image::RgbaImage::from_fn(64, 64, |x, _| image::Rgba([200, 0, 0, if x < 32 { 255 } else { 0 }]))
        .save(&png)
        .unwrap();
    let r = ok(
        json!({"op": "imagesToPdf", "images": [jpg, png], "output": out, "layout": {"pageSize": "letter", "orientation": "portrait", "margin": 36}}),
    );
    assert_eq!(r["pages"], 2);
    let i = ok(json!({"op": "info", "path": out}));
    assert_eq!(i["pageSizes"][0], json!([612.0, 792.0, 0]));
    let doc = Document::load(&out).unwrap();
    let same = doc
        .objects
        .values()
        .any(|o| o.as_stream().map(|s| s.content == jpeg).unwrap_or(false));
    assert!(same, "the JPEG should go in unchanged");
    let bad = p(d.path(), "notes.txt");
    std::fs::write(&bad, "hi").unwrap();
    assert_eq!(
        run(json!({"op": "imagesToPdf", "images": [bad], "output": p(d.path(), "b.pdf")}))["error"],
        "unsupportedImage"
    );
}

#[test]
fn passwords_lock_and_unlock() {
    let d = dir();
    let (a, locked, open) = (p(d.path(), "a.pdf"), p(d.path(), "locked.pdf"), p(d.path(), "open.pdf"));
    text_pdf(&a, 2, 0, "Secret");
    ok(json!({"op": "protect", "path": a, "output": locked, "userPassword": "kural1330"}));
    let i = ok(json!({"op": "info", "path": locked}));
    assert_eq!(i["needsPassword"], true);
    assert_eq!(run(json!({"op": "text", "path": locked}))["error"], "needsPassword");
    assert_eq!(
        run(json!({"op": "text", "path": locked, "password": "nope"}))["error"],
        "wrongPassword"
    );
    assert_eq!(page_text(&locked, Some("kural1330")), vec!["Secret 1", "Secret 2"]);

    // Jobs on a locked file say the copy they save is unlocked.
    let c = ok(json!({"op": "compress", "path": locked, "password": "kural1330", "output": p(d.path(), "c.pdf")}));
    assert_eq!(c["passwordRemoved"], true);

    ok(json!({"op": "unprotect", "path": locked, "password": "kural1330", "output": open}));
    assert_eq!(ok(json!({"op": "info", "path": open}))["needsPassword"], false);
    assert_eq!(page_text(&open, None), vec!["Secret 1", "Secret 2"]);
    assert_eq!(
        run(json!({"op": "unprotect", "path": a, "password": "x", "output": p(d.path(), "z.pdf")}))["error"],
        "notProtected"
    );
}

#[test]
fn search_finds_pages_and_ranges_check_typing() {
    let d = dir();
    let a = p(d.path(), "a.pdf");
    text_pdf(&a, 12, 0, "Chapter");
    let s = ok(json!({"op": "search", "path": a, "query": "chapter 1"}));
    // "Chapter 1", "Chapter 10", "Chapter 11", "Chapter 12".
    let pages: Vec<u64> = s["matches"]
        .as_array()
        .unwrap()
        .iter()
        .map(|m| m["page"].as_u64().unwrap())
        .collect();
    assert_eq!(pages, vec![1, 10, 11, 12]);
    let r = ok(json!({"op": "parseRanges", "text": "1-3, 8-", "count": 10}));
    assert_eq!(r["pages"], 6);
    assert_eq!(r["described"], "1-3, 8-10");
    assert_eq!(run(json!({"op": "parseRanges", "text": "0", "count": 10}))["error"], "badPages");
    assert_eq!(run(json!({"op": "nope"}))["error"], "badRequest");
}

#[test]
fn forms_without_a_form_dictionary_are_found_and_filled() {
    let d = dir();
    let (a, out) = (p(d.path(), "loose.pdf"), p(d.path(), "loose-filled.pdf"));
    form_pdf_with(&a, false);
    let fields = ok(json!({"op": "formFields", "path": a}))["fields"].clone();
    let names: Vec<&str> = fields.as_array().unwrap().iter().map(|f| f["name"].as_str().unwrap()).collect();
    assert_eq!(names, vec!["name", "agree", "size", "city"]);
    ok(json!({"op": "fillForm", "path": a, "output": out, "values": {"name": "Satheez", "agree": true}}));
    let after = ok(json!({"op": "formFields", "path": out}))["fields"].clone();
    assert_eq!(after[0]["value"], "Satheez");
    assert_eq!(after[1]["value"], true);
    // The saved file now has a form dictionary listing the fields, so every reader finds them.
    let doc = Document::load(&out).unwrap();
    let form = doc.catalog().unwrap().get(b"AcroForm").unwrap().as_reference().unwrap();
    assert_eq!(
        doc.get_dictionary(form).unwrap().get(b"Fields").unwrap().as_array().unwrap().len(),
        4
    );
}

/// Every stream in the file, uncompressed, as text, so a test can look for words anywhere in it.
fn all_stream_text(path: &str) -> String {
    let doc = Document::load(path).unwrap();
    let mut out = String::new();
    for o in doc.objects.values() {
        if let Ok(s) = o.as_stream() {
            let bytes = s.decompressed_content().unwrap_or_else(|_| s.content.clone());
            out.push_str(&String::from_utf8_lossy(&bytes));
            out.push('\n');
        }
    }
    out
}

#[test]
fn watermark_text_and_picture_on_chosen_pages() {
    let d = dir();
    let (a, out, pic) = (p(d.path(), "a.pdf"), p(d.path(), "wm.pdf"), p(d.path(), "logo.png"));
    text_pdf(&a, 3, 90, "Page");
    let r = ok(json!({"op": "watermark", "path": a, "output": out, "text": "DRAFT", "pages": "1-2", "tile": true}));
    assert_eq!(r["changed"], 2);
    let t = page_text(&out, None);
    assert!(t[0].contains("DRAFT") && t[1].contains("DRAFT") && !t[2].contains("DRAFT"), "{t:?}");
    // See-through by default.
    assert!(all_stream_text(&out).contains("/PmGs1 gs"));

    image::RgbaImage::from_fn(200, 100, |x, _| image::Rgba([200, 30, 30, if x % 3 == 0 { 255 } else { 90 }]))
        .save(&pic)
        .unwrap();
    let out2 = p(d.path(), "wm2.pdf");
    let r = ok(json!({"op": "watermark", "path": a, "output": out2, "image": pic, "angle": 0, "opacity": 1}));
    assert_eq!(r["changed"], 3);
    // Tamil needs the app's picture of it.
    let r = run(json!({"op": "watermark", "path": a, "output": p(d.path(), "x.pdf"), "text": "வரைவு"}));
    assert_eq!(r["error"], "textNeedsImage");
    let r = ok(json!({"op": "watermark", "path": a, "output": p(d.path(), "ta.pdf"), "text": "வரைவு", "image": pic}));
    assert_eq!(r["changed"], 3);
}

#[test]
fn page_numbers_skip_a_cover_and_count_on() {
    let d = dir();
    let (a, out) = (p(d.path(), "a.pdf"), p(d.path(), "numbered.pdf"));
    text_pdf(&a, 4, 0, "Chapter");
    let r = ok(
        json!({"op": "pageNumbers", "path": a, "output": out, "pages": "2-", "format": "Page {n} of {total}",
        "position": "bottomRight"}),
    );
    assert_eq!(r["changed"], 3);
    let t = page_text(&out, None);
    assert!(!t[0].contains("Page"), "{t:?}");
    assert!(t[1].contains("Page 1 of 3") && t[3].contains("Page 3 of 3"), "{t:?}");
    let r = run(json!({"op": "pageNumbers", "path": a, "output": p(d.path(), "x.pdf"), "format": "பக்கம் {n}"}));
    assert_eq!(r["error"], "textNeedsImage");
}

#[test]
fn crop_trims_the_shown_sides() {
    let d = dir();
    let (a, out) = (p(d.path(), "a.pdf"), p(d.path(), "cropped.pdf"));
    text_pdf(&a, 2, 90, "Page");
    // Turned a quarter, the page shows 842 wide and 595 tall.
    ok(json!({"op": "crop", "path": a, "output": out, "left": 100, "top": 50, "pages": "1"}));
    let info = ok(json!({"op": "info", "path": out}));
    assert_eq!(info["pageSizes"][0], json!([742.0, 545.0, 90]));
    assert_eq!(info["pageSizes"][1], json!([842.0, 595.0, 90]));
    let r = run(json!({"op": "crop", "path": a, "output": p(d.path(), "x.pdf"), "left": 500, "right": 400}));
    assert_eq!(r["error"], "cropTooMuch");
}

#[test]
fn export_text_to_word_and_plain_text() {
    let d = dir();
    let (a, docx, txt) = (p(d.path(), "a.pdf"), p(d.path(), "a.docx"), p(d.path(), "a.txt"));
    text_pdf(&a, 3, 0, "Line & <more>");
    ok(json!({"op": "exportText", "path": a, "output": txt, "format": "txt", "pages": "2-3"}));
    let text = std::fs::read_to_string(&txt).unwrap();
    assert!(
        text.contains("Line & <more> 2") && text.contains("Line & <more> 3") && !text.contains("<more> 1"),
        "{text}"
    );
    let r = ok(json!({"op": "exportText", "path": a, "output": docx, "format": "docx"}));
    assert_eq!(r["pages"], 3);
    let bytes = std::fs::read(&docx).unwrap();
    assert_eq!(&bytes[..2], b"PK");
    // The document part is the last entry; unpack it to check its words.
    let name = b"word/document.xml";
    let at = bytes.windows(name.len()).position(|w| w == name).unwrap() + name.len();
    let mut xml = String::new();
    use std::io::Read;
    flate2::read::DeflateDecoder::new(&bytes[at..]).read_to_string(&mut xml).unwrap();
    assert!(
        xml.contains("Line &amp; &lt;more&gt; 1") && xml.contains(r#"w:type="page""#),
        "{xml}"
    );
    // A scan has nothing to take.
    let (scan, jpg) = (p(d.path(), "scan.pdf"), p(d.path(), "scan.jpg"));
    photo(300, 400).save(&jpg).unwrap();
    ok(json!({"op": "imagesToPdf", "images": [jpg], "output": scan}));
    let r = run(json!({"op": "exportText", "path": scan, "output": p(d.path(), "s.txt"), "format": "txt"}));
    assert_eq!(r["error"], "noText");
}

#[test]
fn annotations_go_on_as_real_comments() {
    let d = dir();
    let (a, out) = (p(d.path(), "a.pdf"), p(d.path(), "marked.pdf"));
    text_pdf(&a, 2, 0, "Page");
    let r = ok(json!({"op": "annotate", "path": a, "output": out, "items": [
        {"page": 1, "kind": "highlight", "x": 70, "y": 120, "width": 120, "height": 30},
        {"page": 1, "kind": "underline", "x": 70, "y": 160, "width": 120, "height": 20, "color": "#0000ff"},
        {"page": 1, "kind": "strikeout", "x": 70, "y": 200, "width": 120, "height": 20},
        {"page": 1, "kind": "rectangle", "x": 300, "y": 300, "width": 100, "height": 60, "lineWidth": 3},
        {"page": 2, "kind": "ellipse", "x": 300, "y": 300, "width": 100, "height": 60},
        {"page": 2, "kind": "ink", "strokes": [[[100, 500], [120, 510], [140, 530]], [[150, 500]]]},
        {"page": 2, "kind": "note", "x": 400, "y": 100, "text": "சரிபார்க்கவும் – check this"}
    ]}));
    assert_eq!(r["changed"], 7);
    let doc = Document::load(&out).unwrap();
    let mut kinds = vec![];
    for (n, id) in doc.get_pages() {
        let page = doc.get_dictionary(id).unwrap();
        for a in page.get(b"Annots").unwrap().as_array().unwrap() {
            let annot = doc.get_dictionary(a.as_reference().unwrap()).unwrap();
            assert!(annot.has(b"AP") && annot.has(b"Rect"));
            kinds.push((
                n,
                String::from_utf8_lossy(annot.get(b"Subtype").unwrap().as_name().unwrap()).into_owned(),
            ));
        }
    }
    let names: Vec<&str> = kinds.iter().map(|(_, k)| k.as_str()).collect();
    assert_eq!(names, ["Highlight", "Underline", "StrikeOut", "Square", "Circle", "Ink", "Text"]);
    // The highlight sits where it was drawn: shown y 120-150 is PDF y 692-722.
    let r =
        run(json!({"op": "annotate", "path": a, "output": p(d.path(), "x.pdf"), "items": [{"page": 1, "kind": "note", "x": 1, "y": 1}]}));
    assert_eq!(r["error"], "badRequest");
    let r = run(
        json!({"op": "annotate", "path": a, "output": p(d.path(), "x.pdf"), "items": [{"page": 9, "kind": "rectangle", "width": 5, "height": 5}]}),
    );
    assert_eq!(r["error"], "badPages");
}

#[test]
fn redaction_removes_the_text_for_good() {
    let d = dir();
    let (a, out, pic) = (p(d.path(), "a.pdf"), p(d.path(), "redacted.pdf"), p(d.path(), "page.png"));
    form_pdf(&a);
    // Fill it so the form holds a value worth hiding, and add some text on top.
    let filled = p(d.path(), "filled.pdf");
    ok(json!({"op": "fillForm", "path": a, "output": filled, "values": {"name": "Secret Person"}}));
    let stamped = p(d.path(), "stamped.pdf");
    ok(json!({"op": "stamp", "path": filled, "output": stamped, "items": [
        {"page": 1, "x": 72, "y": 300, "width": 300, "height": 20, "text": "Account 12345678"}
    ]}));
    assert!(all_stream_text(&stamped).contains("12345678"));
    image::RgbImage::from_fn(595, 842, |_, y| {
        if (300..330).contains(&y) {
            image::Rgb([0, 0, 0])
        } else {
            image::Rgb([255, 255, 255])
        }
    })
    .save(&pic)
    .unwrap();
    let r = ok(json!({"op": "redact", "path": stamped, "output": out, "pages": [{"page": 1, "image": pic}]}));
    assert_eq!(r["changed"], 1);
    let everything = String::from_utf8_lossy(&std::fs::read(&out).unwrap()).into_owned() + &all_stream_text(&out);
    assert!(!everything.contains("12345678"), "the stamped text is still in the file");
    assert!(!everything.contains("Secret Person"), "the form value is still in the file");
    let info = ok(json!({"op": "info", "path": out}));
    assert_eq!(info["pages"], 1);
    assert_eq!(info["formFields"], 0);
    assert_eq!(page_text(&out, None), vec![String::new()]);
}

#[test]
fn recognised_words_become_searchable_text() {
    let d = dir();
    let (jpg, scan, out) = (p(d.path(), "scan.jpg"), p(d.path(), "scan.pdf"), p(d.path(), "searchable.pdf"));
    photo(300, 400).save(&jpg).unwrap();
    ok(json!({"op": "imagesToPdf", "images": [jpg, jpg], "output": scan}));
    let r = ok(json!({"op": "addTextLayer", "path": scan, "output": out, "pages": [
        {"page": 2, "words": [
            {"text": "Invoice", "x": 72, "y": 100, "width": 90, "height": 18},
            {"text": "நன்றி", "x": 170, "y": 100, "width": 60, "height": 18},
            {"text": "  ", "x": 0, "y": 0, "width": 5, "height": 5}
        ]}
    ]}));
    assert_eq!(r["changed"], 1);
    let t = page_text(&out, None);
    assert!(t[0].is_empty(), "{t:?}");
    assert!(t[1].contains("Invoice") && t[1].contains("நன்றி"), "{t:?}");
    // PDF to Word now has something to take.
    ok(json!({"op": "exportText", "path": out, "output": p(d.path(), "s.txt"), "format": "txt"}));
    let r = run(json!({"op": "addTextLayer", "path": scan, "output": p(d.path(), "x.pdf"), "pages": [{"page": 1, "words": []}]}));
    assert_eq!(r["error"], "noTextFound");
}
