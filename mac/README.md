# Pdfmark for Mac

SwiftUI app for macOS 14 and later. PDF pages are drawn by macOS's own PDF engine (PDFKit); every
job that changes a file (merge, split, organise, compress, sign, fill, annotate, redact, watermark,
page numbers, crop, PDF to Word, passwords) runs in the shared
Rust engine in `../core`, the same one the Windows app uses.

```sh
./build.sh            # test, then build build/Pdfmark.app
./build.sh --run      # build and open
./build.sh --install  # build, copy to /Applications, open
```

Needs Rust (rustup.rs), nasm (`brew install nasm`) and Xcode's command line tools.

- `Sources/PdfmarkKit`: tools, strings, names, sizes and calls into the engine (Foundation only, tested).
- `Sources/Pdfmark`: the app. `SelfTest.swift` runs every tool without a window
  (`Pdfmark --self-test <folder>`); `ScreenshotTour.swift` makes the README pictures.
- Saved signatures are kept in the login keychain.
