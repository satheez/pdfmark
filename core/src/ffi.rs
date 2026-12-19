//! The C interface the Mac (Swift) and Windows (C#) apps call. One call takes a JSON request
//! ({"op": "merge", …}) and returns a JSON answer. Free every returned string with pdfmark_free.
//! Calls are safe from many threads at once.

use std::ffi::{c_char, CStr, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};

use serde_json::json;

fn out(text: String) -> *mut c_char {
    CString::new(text)
        .unwrap_or_else(|_| CString::new("{\"ok\":false,\"error\":\"internal\"}").unwrap())
        .into_raw()
}

/// {"ok":true,"version":"0.1.0",…}
#[no_mangle]
pub extern "C" fn pdfmark_version() -> *mut c_char {
    out(crate::about().to_string())
}

/// Runs one request. See ops::Request for the requests and docs/ENGINE.md for the answers.
///
/// # Safety
/// `request_json` must be null or a NUL-terminated UTF-8 string.
#[no_mangle]
pub unsafe extern "C" fn pdfmark_run(request_json: *const c_char) -> *mut c_char {
    if request_json.is_null() {
        return out(json!({"ok": false, "error": "badRequest", "detail": "null"}).to_string());
    }
    let text = match unsafe { CStr::from_ptr(request_json) }.to_str() {
        Ok(t) => t.to_owned(),
        Err(_) => return out(json!({"ok": false, "error": "badRequest", "detail": "not UTF-8"}).to_string()),
    };
    match catch_unwind(AssertUnwindSafe(|| crate::run_json(&text))) {
        Ok(v) => out(v.to_string()),
        Err(_) => out(json!({"ok": false, "error": "internal", "detail": "the engine stopped unexpectedly"}).to_string()),
    }
}

/// Frees a string returned by any pdfmark_ call.
///
/// # Safety
/// `s` must be null or a string returned by a pdfmark_ call, freed only once.
#[no_mangle]
pub unsafe extern "C" fn pdfmark_free(s: *mut c_char) {
    if !s.is_null() {
        drop(unsafe { CString::from_raw(s) });
    }
}
