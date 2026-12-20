//! Pdfmark's PDF engine, shared by the Mac and Windows apps (through the C interface in ffi.rs) and
//! by the `pdfmark` command-line tool. Everything runs on the person's own computer; nothing is
//! uploaded anywhere.

pub mod annotate;
pub mod assemble;
pub mod compress;
pub mod crop;
pub mod draw;
pub mod error;
pub mod export;
pub mod ffi;
pub mod forms;
pub mod images;
pub mod io;
pub mod ocr;
pub mod ops;
pub mod page;
pub mod protect;
pub mod ranges;
pub mod redact;
pub mod stamp;
pub mod watermark;

pub use error::{Error, Result};
pub use ops::{run, run_json, Request};

use serde_json::{json, Value};

pub const VERSION: &str = env!("CARGO_PKG_VERSION");

/// The engine's version and what it can do.
pub fn about() -> Value {
    json!({
        "ok": true,
        "version": VERSION,
        "ops": ["info", "text", "search", "parseRanges", "merge", "split", "organise", "compress", "stamp",
                "formFields", "fillForm", "imagesToPdf", "protect", "unprotect", "watermark", "pageNumbers", "crop",
                "exportText", "annotate", "redact", "addTextLayer"],
        "images": ["jpeg", "png", "webp", "tiff", "bmp", "gif"],
        "libraries": { "pdf": "lopdf", "jpeg": "mozjpeg", "images": "image" }
    })
}
