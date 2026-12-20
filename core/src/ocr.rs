//! Text recognition's last step: the words the app recognised on a scanned page go on that page
//! as invisible text, placed over the picture of each word. The page looks the same, but its text
//! can now be searched, selected, copied and taken out by PDF to Word.
//!
//! The apps do the recognising with the system's own engine (Vision on the Mac, Windows.Media.Ocr
//! on Windows) and send the words with their boxes, in points as the page is shown.

use lopdf::{dictionary, Document, Object, ObjectId, Stream};
use serde::Deserialize;

use crate::draw::add_font;
use crate::error::{Error, Result};
use crate::page::{add_on_top, f, matrix, own_resources, page_id, Geometry};

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Word {
    pub text: String,
    pub x: f64,
    pub y: f64,
    pub width: f64,
    pub height: f64,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PageWords {
    /// Page number, from 1.
    pub page: u32,
    pub words: Vec<Word>,
}

/// A font for text that is never drawn: every character is one UTF-16 unit, its own code, one em
/// wide, and maps straight back to itself, so readers can turn it into text again.
fn invisible_font(doc: &mut Document) -> ObjectId {
    let mut cmap = String::from(concat!(
        "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n",
        "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n",
        "/CMapName /Pdfmark-UCS def\n/CMapType 2 def\n",
        "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n",
    ));
    // A range may only vary in its last byte, so there is one for each first byte; 100 per block.
    for block in (0..256u32).collect::<Vec<_>>().chunks(100) {
        cmap.push_str(&format!("{} beginbfrange\n", block.len()));
        for hi in block {
            cmap.push_str(&format!("<{hi:02X}00> <{hi:02X}FF> <{hi:02X}00>\n"));
        }
        cmap.push_str("endbfrange\n");
    }
    cmap.push_str("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
    let mut to_unicode = Stream::new(dictionary! {}, cmap.into_bytes());
    let _ = to_unicode.compress();
    let to_unicode = doc.add_object(to_unicode);
    let descriptor = doc.add_object(dictionary! {
        "Type" => "FontDescriptor",
        "FontName" => "PdfmarkInvisible",
        "Flags" => 4,
        "FontBBox" => vec![0.into(), Object::Integer(-200), 1000.into(), 800.into()],
        "ItalicAngle" => 0,
        "Ascent" => 800,
        "Descent" => -200,
        "CapHeight" => 700,
        "StemV" => 80,
    });
    let cid_font = doc.add_object(dictionary! {
        "Type" => "Font",
        "Subtype" => "CIDFontType2",
        "BaseFont" => "PdfmarkInvisible",
        "CIDSystemInfo" => dictionary! { "Registry" => Object::string_literal("Adobe"), "Ordering" => Object::string_literal("Identity"), "Supplement" => 0 },
        "FontDescriptor" => descriptor,
        "DW" => 1000,
        "CIDToGIDMap" => "Identity",
    });
    doc.add_object(dictionary! {
        "Type" => "Font",
        "Subtype" => "Type0",
        "BaseFont" => "PdfmarkInvisible",
        "Encoding" => "Identity-H",
        "DescendantFonts" => vec![Object::Reference(cid_font)],
        "ToUnicode" => to_unicode,
    })
}

/// The text as two-byte codes, in hex for a content stream. Characters outside the basic plane
/// and control characters are left out.
fn hex_codes(text: &str) -> (String, usize) {
    let units: Vec<u16> = text
        .chars()
        .filter(|c| (*c as u32) <= 0xFFFF && !c.is_control())
        .map(|c| c as u32 as u16)
        .collect();
    let hex: String = units.iter().map(|u| format!("{u:04X}")).collect();
    (format!("<{hex}>"), units.len())
}

/// Puts the words on their pages and returns how many pages got text.
pub fn add_text_layer(doc: &mut Document, pages: &[PageWords]) -> Result<usize> {
    if pages.iter().all(|p| p.words.iter().all(|w| w.text.trim().is_empty())) {
        return Err(Error::new("noTextFound", "no words were recognised"));
    }
    let font = invisible_font(doc);
    let mut done = 0;
    for p in pages {
        let words: Vec<&Word> = p
            .words
            .iter()
            .filter(|w| !w.text.trim().is_empty() && w.width > 0.0 && w.height > 0.0)
            .collect();
        if words.is_empty() {
            continue;
        }
        let id = page_id(doc, p.page)?;
        let geo = Geometry::of(doc, id);
        let mut res = own_resources(doc, id)?;
        let name = add_font(&mut res, font);
        let mut content = String::from("q\n");
        for w in words {
            let (hex, count) = hex_codes(w.text.trim());
            if count == 0 {
                continue;
            }
            let size = w.height.clamp(1.0, 500.0);
            // Each character is one em wide: stretch the run so it covers the word's box.
            let stretch = 100.0 * w.width / (count as f64 * size);
            let baseline = geo.text_matrix(w.x, w.y + w.height * 0.8);
            content.push_str(&format!(
                "q {} cm BT 3 Tr /{} {} Tf {} Tz 0 0 Td {} Tj ET Q\n",
                matrix(&baseline),
                name,
                f(size),
                f(stretch),
                hex
            ));
        }
        content.push_str("Q\n");
        add_on_top(doc, id, res, content.into_bytes())?;
        done += 1;
    }
    Ok(done)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn codes_are_utf16_units() {
        assert_eq!(hex_codes("Aத"), ("<00410BA4>".to_string(), 2));
        assert_eq!(hex_codes("a\u{1F600}b").1, 2);
    }
}
