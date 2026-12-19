# Third-party software in Pdfmark

Pdfmark is MIT licensed. It is built on these open-source libraries, each under its own licence:

| Library | Used for | Licence |
| --- | --- | --- |
| [lopdf](https://github.com/J-F-Liu/lopdf) | Reading and writing PDF files | MIT |
| [mozjpeg](https://github.com/mozilla/mozjpeg) (through the `mozjpeg` crate) | Re-saving pictures when compressing | IJG, BSD-3-Clause, zlib |
| [image](https://github.com/image-rs/image) | Reading pictures | MIT or Apache-2.0 |
| [flate2](https://github.com/rust-lang/flate2-rs) | Compressing PDF streams | MIT or Apache-2.0 |
| [encoding_rs](https://github.com/hsivonen/encoding_rs) | Text encodings | MIT or Apache-2.0 |
| [serde](https://serde.rs) and serde_json | The engine's requests and answers | MIT or Apache-2.0 |

The Mac app draws pages with macOS's PDFKit. The Windows app draws pages with Windows' own
PDF engine (Windows.Data.Pdf). No AGPL software (such as Ghostscript or MuPDF) is used.

Each crate's full licence text is in its source package; `cargo about` or `cargo license` lists
them all with their versions.
