use std::fmt;

/// A failure the apps can show. `code` picks the sentence from shared/strings (error.<code>).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Error {
    pub code: &'static str,
    pub detail: String,
}

impl Error {
    pub fn new(code: &'static str, detail: impl Into<String>) -> Self {
        Error {
            code,
            detail: detail.into(),
        }
    }

    pub fn not_found(d: impl Into<String>) -> Self {
        Self::new("notFound", d)
    }
    pub fn read(d: impl Into<String>) -> Self {
        Self::new("readFailed", d)
    }
    /// The file isn't a PDF, or is too damaged to open.
    pub fn not_pdf(d: impl Into<String>) -> Self {
        Self::new("notPdf", d)
    }
    /// The file has a password and none was given.
    pub fn needs_password(d: impl Into<String>) -> Self {
        Self::new("needsPassword", d)
    }
    pub fn wrong_password(d: impl Into<String>) -> Self {
        Self::new("wrongPassword", d)
    }
    pub fn damaged(d: impl Into<String>) -> Self {
        Self::new("damaged", d)
    }
    pub fn write(d: impl Into<String>) -> Self {
        Self::new("writeFailed", d)
    }
    pub fn request(d: impl Into<String>) -> Self {
        Self::new("badRequest", d)
    }
    pub fn pages(d: impl Into<String>) -> Self {
        Self::new("badPages", d)
    }
    pub fn image(d: impl Into<String>) -> Self {
        Self::new("unsupportedImage", d)
    }
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}: {}", self.code, self.detail)
    }
}

impl std::error::Error for Error {}

impl From<lopdf::Error> for Error {
    fn from(e: lopdf::Error) -> Self {
        Error::damaged(e.to_string())
    }
}

pub type Result<T> = std::result::Result<T, Error>;
