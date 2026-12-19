//! Adding and removing a password. New passwords use AES-256, which every current reader opens.

use std::collections::BTreeMap;
use std::sync::Arc;

use lopdf::encryption::crypt_filters::{Aes256CryptFilter, CryptFilter};
use lopdf::{Document, EncryptionState, EncryptionVersion, Permissions};

use crate::error::{Error, Result};

/// Locks the document with `user_password` (needed to open it). The owner password (needed to
/// change it) is the same unless one is given.
pub fn protect(doc: &mut Document, user_password: &str, owner_password: Option<&str>) -> Result<()> {
    if user_password.is_empty() {
        return Err(Error::request("empty password"));
    }
    if user_password.chars().count() > 127 {
        return Err(Error::request("the password is longer than 127 characters"));
    }
    let owner = owner_password.filter(|p| !p.is_empty()).unwrap_or(user_password);
    let mut key = [0u8; 32];
    getrandom::fill(&mut key).map_err(|e| Error::new("internal", e.to_string()))?;
    let filter: Arc<dyn CryptFilter> = Arc::new(Aes256CryptFilter);
    let version = EncryptionVersion::V5 {
        encrypt_metadata: true,
        crypt_filters: BTreeMap::from([(b"StdCF".to_vec(), filter)]),
        file_encryption_key: &key,
        stream_filter: b"StdCF".to_vec(),
        string_filter: b"StdCF".to_vec(),
        owner_password: owner,
        user_password,
        permissions: Permissions::all(),
    };
    let state = EncryptionState::try_from(version).map_err(|e| Error::new("internal", e.to_string()))?;
    if doc.version.as_str() < "1.7" {
        doc.version = "1.7".into();
    }
    doc.encrypt(&state).map_err(|e| Error::new("internal", e.to_string()))
}
