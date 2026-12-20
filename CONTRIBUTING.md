# Contributing

## How the repository is laid out

| Folder | What's in it |
| --- | --- |
| `core/` | The PDF engine, in Rust, built on lopdf: merge, split, organise, compress, stamp (signatures and text), forms, pictures to PDF, passwords, search, watermarks, page numbers, crop, annotations, redaction and PDF to Word. Both apps call it through a small C interface (`core/include/pdfmark.h`) that takes and returns JSON. |
| `cli/` | `pdfmark`, a command-line tool around the engine, for testing and scripts |
| `shared/` | What both apps use: the tools and their options (`tools.json`), text in English and Tamil (`strings/`), and test cases (`tests/`) |
| `mac/` | The Mac app: Swift and SwiftUI, built with Swift Package Manager. It links the engine as a static library and draws pages with PDFKit. |
| `windows/` | The Windows app: C# and WPF on .NET 10. It loads the engine as `pdfmark_core.dll` and draws pages with Windows.Data.Pdf. |
| `scripts/` | `check-shared.mjs` checks `shared/`; `make-icon.py` draws the app icon |
| `docs/` | The README screenshots. The Build workflow makes new ones each time; run **Actions > Update screenshots** to copy them into `docs/images`. |

The rule: anything both apps must agree on goes in `shared/` or in the engine, with a test case. Both apps' tests run the cases in `shared/tests/`, so they can't drift apart.

The apps only draw pages; every change to a PDF is made by the engine, so a fix there fixes both apps.

## Building

You need [Rust](https://rustup.rs) for the engine, and [NASM](https://www.nasm.us) for the fast JPEG code.

- **Engine:** `cargo test` runs the engine's tests. `PDFMARK_KEEP_TEST_FILES=1 cargo test` keeps the PDFs the tests make, to look at.
- **Shared:** `node scripts/check-shared.mjs`
- **Mac** (macOS 14+, Xcode 16 or the Swift 6 toolchain, and `brew install nasm`): `./mac/build.sh` builds the engine, tests, and builds `mac/build/Pdfmark.app`. `./mac/build.sh --run` also opens it.
- **Windows** (the .NET 10 SDK, and `choco install nasm`): `./windows/build.ps1` builds the engine, tests, and builds `windows/out/x64/Pdfmark.exe`.

Both apps have a self-test that makes sample files, runs every tool the way the app does and checks the results with the system's own PDF reader: `Pdfmark --self-test <folder>`. The Build workflow runs it on GitHub's Mac and Windows machines.

## Adding text

Add the key to both `shared/strings/en.json` and `shared/strings/ta.json`. The shared check fails if a key is missing from either, or if their `{placeholders}` differ.

## Making a release

1. Put the new version in `Cargo.toml` (`[workspace.package]`), `mac/Resources/Info.plist` (`CFBundleShortVersionString` and `CFBundleVersion`) and `windows/Directory.Build.props` (`<Version>`).
2. Add a `## <version>` section at the top of `CHANGELOG.md`.
3. Commit and push, then either press **Run workflow** on GitHub under **Actions > Release**, or push a tag: `git tag v0.1.0 && git push origin v0.1.0`.
4. The release is saved as a draft. Read it over under **Releases**, then press **Publish release**.
