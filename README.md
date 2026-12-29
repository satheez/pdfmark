<p align="center">
  <img src="assets/AppIcon.png" alt="Pdfmark icon" width="128">
</p>

<h1 align="center">Pdfmark</h1>

<p align="center">
  <b>Every PDF tool. Free. Offline. No uploads.</b><br>
  A free, open-source PDF toolkit for Mac and Windows, in English and Tamil.
</p>

<p align="center">
  Website: <a href="https://satheez.dev/apps/pdfmark/">https://satheez.dev/apps/pdfmark/</a>
</p>

<p align="center">
  <a href="https://github.com/satheez/pdfmark/actions/workflows/ci.yml"><img src="https://github.com/satheez/pdfmark/actions/workflows/ci.yml/badge.svg" alt="Build"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-MIT-BE123C.svg" alt="Licence: MIT"></a>
  <img src="https://img.shields.io/badge/macOS-14%2B-EF4444.svg" alt="macOS 14 or later">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-F59E0B.svg" alt="Windows 10 or 11">
</p>

<p align="center">
  <img src="docs/images/mac-home.png" alt="Pdfmark on a Mac: the home screen with the tools and recent files" width="900">
</p>

## What is Pdfmark?

Merging two PDFs, making a scan small enough for a job portal, or signing a contract shouldn't mean uploading your ID card or bank statement to a website you don't know. Pdfmark does all of it on your own computer.

Drop your files on the window, pick a tool, and save. Your original files are never changed.

- **Free and open source.** No account, no subscription, no adverts, no daily limit.
- **Private.** Everything happens on your computer. Nothing is uploaded, and it works without the internet.
- **Safe.** Results are always saved as new files. Pdfmark won't write over a file you started from.
- **Mac and Windows**, in **English and தமிழ்**.

**Contents:** [Download](#download-and-install) · [The tools](#the-tools) · [How to use it](#how-to-use-it) · [Screenshots](#screenshots) · [Questions](#questions) · [For developers](#for-developers) · [Licence](#licence)

## Download and install

Go to the **[latest release](https://github.com/satheez/pdfmark/releases/latest)** and download the file for your computer from **Assets** at the bottom of the page.

### Mac

You need macOS 14 Sonoma or later. It works on both Apple silicon (M1 and later) and Intel Macs.

1. Download **Pdfmark-…-mac.zip** and double-click it to unzip it.
2. Drag **Pdfmark** into your **Applications** folder.
3. Open Pdfmark. The first time, your Mac says it can't check the app, because Pdfmark isn't registered with Apple's paid developer program. Click **Done** (or **Cancel**).
4. Open **System Settings > Privacy & Security**, scroll down, and click **Open Anyway** next to Pdfmark. Enter your password if asked.

From then on, Pdfmark opens like any other app. On macOS 14 you can instead right-click Pdfmark in Applications and choose **Open**, then **Open** again.

To make Pdfmark open PDFs when you double-click them, select a PDF in Finder, press **⌘I**, choose **Pdfmark** under **Open with**, and click **Change All…**.

### Mac, with Homebrew

If you use [Homebrew](https://brew.sh):

```sh
brew install --cask satheez/tap/pdfmark
```

The first time you open it, click **Open Anyway** in **System Settings > Privacy & Security**, as in step 4 above. Update with `brew upgrade --cask pdfmark`.

### Windows

You need Windows 10 or 11, 64-bit. Nothing else needs to be installed.

1. Download **Pdfmark-…-windows-x64.zip**.
2. Right-click it, choose **Extract All**, and pick a folder, such as your Documents.
3. Open **Pdfmark.exe** in that folder. To find it again easily, right-click it and choose **Pin to Start**.
4. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. This appears because the app is new and not yet signed.

To open PDFs with Pdfmark, right-click a PDF, choose **Open with > Choose another app**, and pick **Pdfmark.exe**.

For **iPhone photos (HEIC)** in Pictures to PDF, install the free **HEIF Image Extensions** and **HEVC Video Extensions** from the Microsoft Store.

## The tools

| Tool | What it does |
| --- | --- |
| **Reader** | Opens a PDF with page thumbnails, search, zoom and dark pages for reading at night. |
| **Merge** | Joins PDFs and pictures into one PDF. Drag to change the order, and take only some pages of a file if you like. |
| **Split** | One file per page range (for example `1-3, 5, 8-`), every few pages, every page on its own, or chosen pages into one file. |
| **Organise pages** | Turn, delete, copy and reorder pages by dragging, add blank pages, or insert pages from another PDF. |
| **Annotate** | Highlight, underline and strike out text, draw rectangles, ovals and freehand lines, and add sticky notes. They're saved as real comments, so other PDF readers can show, move or delete them. |
| **Compress** | High quality, Balanced or Smallest, or **fit under a size** in MB for portals with an upload limit. Shows the size before and after. Text and drawings stay sharp; only pictures are made smaller. |
| **Sign** | Draw, type or import your signature, put it on any page and drag it into place. Add text and today's date too. Saved signatures are kept encrypted on your computer. |
| **Redact** | Black out names, numbers or anything else you drag over. Pages with black boxes are saved as pictures, so the hidden text can't be copied, searched or recovered. |
| **Watermark** | Text or a picture, once in the middle or all over the page, straight or diagonal, as faint or strong as you like. Tamil text works too. |
| **Page numbers** | "1", "1 / 12", "Page 1 of 12" or your own header or footer text, in any corner or the middle, starting at any number, and skipping a cover page if you like. |
| **Crop** | Trims margins off every page, or only the pages you choose. Only what's shown changes, so nothing on the page is lost. |
| **Fill in** | Fills a PDF's form fields: text boxes, check boxes and choices. On a PDF without a form, type text anywhere on the page. |
| **Pictures to PDF** | Photos and scans into one PDF, on A4, Letter or the picture's own size, with a margin if you want one. |
| **PDF to pictures** | Saves pages as PNG or JPEG, at 72, 150 or 300 dpi. |
| **Recognise text** | Makes scanned pages searchable and copyable, with your computer's own text recognition. The pages look the same; their words are added as invisible text. |
| **PDF to Word** | Takes the text out as a Word document (.docx) or plain text, with a paragraph for each line and a page break for each page. Scanned pages are read with text recognition first. The layout and pictures aren't kept. |
| **Password** | Locks a PDF with a password (AES-256), or removes the password from one you can open. |
| **Batch** | Compresses, locks or saves as pictures every PDF in a folder. |

## How to use it

1. **Open Pdfmark** and drop files on the window, or click a tool and choose files. One PDF opens in the reader, several PDFs go to Merge, and pictures go to Pictures to PDF.
2. **Pick the options** on the right.
3. Click the **save** button. Pdfmark saves a new file next to the original, such as `Contract-signed.pdf`. Click **Show in folder** to find it.

If a PDF has a password, Pdfmark asks for it when you open the file, and forgets it when you close the app.

### Make a PDF small enough to upload

Drop the file on **Compress**, choose **Fit under a size**, type the portal's limit (for example `2` MB), and click **Compress**. Pdfmark tries steadily smaller settings until the file fits, and tells you if it can't get there.

### Sign a contract

Open the PDF, choose **Sign** from **Tools**, click **New signature** and draw or type it. Click your signature to put it on the page, drag it where it goes, and click **Save signed copy**.

## Screenshots

| Mac | Windows |
| --- | --- |
| <img src="docs/images/mac-viewer.png" alt="Reading a report on a Mac, with page thumbnails" width="440"> | <img src="docs/images/windows-viewer.png" alt="Reading a report on Windows, with page thumbnails" width="440"> |
| <img src="docs/images/mac-merge.png" alt="Merging two PDFs and a photo on a Mac" width="440"> | <img src="docs/images/windows-merge.png" alt="Merging two PDFs and a photo on Windows" width="440"> |
| <img src="docs/images/mac-compress.png" alt="Compressing a scanned letter on a Mac" width="440"> | <img src="docs/images/windows-compress.png" alt="Compressing a scanned letter on Windows" width="440"> |
| <img src="docs/images/mac-organise.png" alt="Organising pages on a Mac" width="440"> | <img src="docs/images/windows-organise.png" alt="Organising pages on Windows" width="440"> |
| <img src="docs/images/mac-sign.png" alt="Signing a report on a Mac" width="440"> | <img src="docs/images/windows-sign.png" alt="Signing a report on Windows" width="440"> |
| <img src="docs/images/mac-fill.png" alt="Filling in a form on a Mac" width="440"> | <img src="docs/images/windows-fill.png" alt="Filling in a form on Windows" width="440"> |
| <img src="docs/images/mac-tamil.png" alt="Pdfmark in Tamil on a Mac" width="440"> | <img src="docs/images/windows-tamil.png" alt="Pdfmark in Tamil on Windows" width="440"> |
| <img src="docs/images/mac-dark.png" alt="Pdfmark in dark mode on a Mac" width="440"> | <img src="docs/images/windows-dark.png" alt="Pdfmark in dark mode on Windows" width="440"> |

## Questions

**Does Pdfmark upload my files?**
No. It makes no network connections at all. You can turn off Wi-Fi and everything still works.

**Will it change my original file?**
No. Every tool saves a new file. If a file with that name already exists, Pdfmark adds a number, such as `Report-signed 2.pdf`.

**Why didn't Compress make my file much smaller?**
Compress makes the pictures inside a PDF smaller. A PDF that is mostly text is usually small already, and Pdfmark never gives you a file bigger than the one you started with.

**Can it remove a password I don't know?**
No. It can only remove a password from a PDF you can open.

**Can I add text in Tamil?**
Yes. Text you add when signing or filling in can be in any language, including Tamil.

**Can it convert to Word?**
Yes, the text: **PDF to Word** saves the words and paragraphs as a .docx or plain text file. The page layout, tables and pictures aren't kept.

**Can it make scanned text searchable (OCR)?**
Yes. **Recognise text** reads scanned pages with your computer's own text recognition (Vision on a Mac, Windows' OCR on Windows), so nothing is uploaded. Which languages it reads depends on your computer; on Windows, add a language with text recognition in **Settings > Time & language** if it says none is set up.

**Can it turn Word, Excel or PowerPoint files into PDFs?**
Not yet. It's planned for a later version.

**Does Redact really remove the text?**
Yes. Each page with black boxes is replaced by a picture of the page with the boxes on it, and its old text, comments and form fields are taken out of the file. Pages without boxes keep their text.

## For developers

Pdfmark is one repository with a shared engine and two native apps.

| Folder | What's in it |
| --- | --- |
| `core/` | The PDF engine, in Rust: merge, split, organise, compress, stamp, forms, pictures, passwords, search, watermarks, page numbers, crop, annotations, redaction and PDF to Word. Both apps call it through a small C interface (`core/include/pdfmark.h`) that takes and returns JSON. |
| `cli/` | `pdfmark`, a command-line tool around the engine, for testing and scripts |
| `shared/` | What both apps use: the tools (`tools.json`), text in English and Tamil (`strings/`), and test cases (`tests/`) |
| `mac/` | The Mac app: Swift and SwiftUI, with PDFKit for drawing pages |
| `windows/` | The Windows app: C# and WPF on .NET 10, with Windows' own PDF engine for drawing pages |
| `scripts/` | `check-shared.mjs` checks `shared/`; `make-icon.py` draws the app icon |

### Command line

```sh
cargo run --release -p pdfmark-cli -- run '{"op":"info","path":"report.pdf"}'
cargo run --release -p pdfmark-cli -- run '{"op":"compress","path":"scan.pdf","output":"scan-small.pdf","preset":"medium","targetBytes":2000000}'
```

Every request is a JSON object with an `op`. The answer is JSON with `"ok": true`, or `"ok": false` and an error code.

### Building from source

You need [Rust](https://rustup.rs) and [NASM](https://www.nasm.us) (for the fast JPEG code).

- **Engine:** `cargo test`
- **Shared files:** `node scripts/check-shared.mjs`
- **Mac** (macOS 14+, Xcode 16 or the Swift 6 toolchain, `brew install nasm`): `./mac/build.sh` builds `mac/build/Pdfmark.app`; `./mac/build.sh --run` also opens it.
- **Windows** (the .NET 10 SDK, `choco install nasm`): `./windows/build.ps1` builds `windows/out/x64/Pdfmark.exe`.

Both apps have a self-test that makes sample files, runs every tool the way the app does and checks the results: `Pdfmark --self-test <folder>`. The Build workflow runs it on GitHub's Mac and Windows machines. See [CONTRIBUTING.md](CONTRIBUTING.md) for more.

## Licence

Pdfmark is free and open source under the [MIT licence](LICENSE). The libraries it uses are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
