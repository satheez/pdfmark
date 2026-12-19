//! Opening PDFs (with or without a password) and saving them safely: always to a new file unless
//! the person chose to replace the original, and through a temporary file so a failed save never
//! leaves half a PDF behind.

use std::io::Write;
use std::path::{Path, PathBuf};

use lopdf::{Document, SaveOptions};

use crate::error::{Error, Result};

/// Reads a file, with errors the apps can show.
pub fn read_bytes(path: &str) -> Result<Vec<u8>> {
    std::fs::read(path).map_err(|e| match e.kind() {
        std::io::ErrorKind::NotFound => Error::not_found(path),
        _ => Error::read(format!("{path}: {e}")),
    })
}

fn looks_like_pdf(bytes: &[u8]) -> bool {
    // The header may sit after some junk, but within the first KB.
    bytes.len() > 8 && bytes[..bytes.len().min(1024)].windows(5).any(|w| w == b"%PDF-")
}

fn is_password_error(e: &lopdf::Error) -> bool {
    matches!(e, lopdf::Error::InvalidPassword | lopdf::Error::Decryption(_))
}

/// Opens a PDF. A file with only an owner password (it opens without asking) opens without one.
pub fn open(path: &str, password: Option<&str>) -> Result<Document> {
    let bytes = read_bytes(path)?;
    open_bytes(&bytes, password, path)
}

pub fn open_bytes(bytes: &[u8], password: Option<&str>, name: &str) -> Result<Document> {
    if !looks_like_pdf(bytes) {
        return Err(Error::not_pdf(name));
    }
    let password = password.filter(|p| !p.is_empty());
    let loaded = match password {
        Some(p) => Document::load_mem_with_options(bytes, lopdf::LoadOptions::with_password(p)),
        None => Document::load_mem(bytes),
    };
    let doc = match loaded {
        Ok(doc) => doc,
        Err(e) if is_password_error(&e) => {
            return Err(if password.is_some() {
                Error::wrong_password(name)
            } else {
                Error::needs_password(name)
            });
        }
        Err(e) => return Err(Error::damaged(format!("{name}: {e}"))),
    };
    if doc.is_encrypted() {
        // Loaded, but the contents are still encrypted: the password didn't open it.
        return Err(if password.is_some() {
            Error::wrong_password(name)
        } else {
            Error::needs_password(name)
        });
    }
    if doc.get_pages().is_empty() {
        return Err(Error::damaged(format!("{name}: no pages")));
    }
    Ok(doc)
}

/// Whether two paths name the same file (both must exist to be compared exactly).
pub fn same_file(a: &str, b: &str) -> bool {
    match (std::fs::canonicalize(a), std::fs::canonicalize(b)) {
        (Ok(x), Ok(y)) => x == y,
        _ => Path::new(a) == Path::new(b),
    }
}

/// Refuses to write over any of `inputs` unless the person chose to replace the original.
pub fn check_output(output: &str, inputs: &[&str], replace_original: bool) -> Result<()> {
    if output.trim().is_empty() {
        return Err(Error::request("no output file"));
    }
    if !replace_original && inputs.iter().any(|i| same_file(i, output)) {
        return Err(Error::new("sameAsOriginal", output));
    }
    Ok(())
}

fn temp_path(output: &Path) -> PathBuf {
    let name = output
        .file_name()
        .map(|n| n.to_string_lossy().to_string())
        .unwrap_or_else(|| "output.pdf".into());
    let mut nonce = [0u8; 4];
    let _ = getrandom::fill(&mut nonce);
    let tag: String = nonce.iter().map(|b| format!("{b:02x}")).collect();
    output.with_file_name(format!(".{name}.{tag}.pdfmark-part"))
}

/// Writes bytes to `output` through a temporary file next to it.
pub fn write_atomic(output: &str, bytes: &[u8]) -> Result<u64> {
    let out = Path::new(output);
    if let Some(dir) = out.parent() {
        if !dir.as_os_str().is_empty() && !dir.exists() {
            std::fs::create_dir_all(dir).map_err(|e| Error::write(format!("{}: {e}", dir.display())))?;
        }
    }
    let tmp = temp_path(out);
    let result = (|| -> std::io::Result<()> {
        let mut f = std::fs::File::create(&tmp)?;
        f.write_all(bytes)?;
        f.sync_all()?;
        drop(f);
        // On Windows rename doesn't replace an existing file.
        if out.exists() {
            std::fs::remove_file(out)?;
        }
        std::fs::rename(&tmp, out)
    })();
    if let Err(e) = result {
        let _ = std::fs::remove_file(&tmp);
        return Err(Error::write(format!("{output}: {e}")));
    }
    Ok(bytes.len() as u64)
}

/// How hard to pack the saved file.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Packing {
    /// Classic layout every reader opens.
    Plain,
    /// Object streams and a compressed cross-reference (PDF 1.5+): smaller, for Compress.
    Tight,
}

/// The document as file bytes.
pub fn to_bytes(doc: &mut Document, packing: Packing) -> Result<Vec<u8>> {
    let mut buf = Vec::new();
    match packing {
        Packing::Plain => doc.save_to(&mut buf).map_err(|e| Error::write(e.to_string()))?,
        Packing::Tight => {
            if doc.version.as_str() < "1.5" {
                doc.version = "1.5".into();
            }
            let options = SaveOptions::builder()
                .use_object_streams(true)
                .use_xref_streams(true)
                .compression_level(9)
                .build();
            doc.save_with_options(&mut buf, options).map_err(|e| Error::write(e.to_string()))?
        }
    }
    Ok(buf)
}

/// Saves the document to `output`, returning the file's size in bytes.
pub fn save(doc: &mut Document, output: &str, packing: Packing) -> Result<u64> {
    let bytes = to_bytes(doc, packing)?;
    write_atomic(output, &bytes)
}
