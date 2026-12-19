# Security

If you find a security problem in Pdfmark, please don't open a public issue. Use **Report a vulnerability** on the repository's Security tab, and I'll reply there.

## What Pdfmark does to stay safe

- It never uploads anything. Files are read and changed on your computer, and the app makes no network connections.
- Every tool saves a new file, written to a temporary file first and then moved into place, so a failed save never leaves half a file. The engine refuses to write over a file it is reading from.
- Passwords you type to open a PDF are kept in memory only until you close the app.
- Saved signatures are encrypted: in the Keychain on a Mac, and with Windows' data protection (DPAPI) for your user on Windows.
- Locked PDFs use AES-256, the strongest encryption PDF readers support.
