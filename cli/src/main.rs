//! pdfmark: the engine on the command line, for checks and scripts.
//!
//!   pdfmark about
//!   pdfmark run '<json request>'      the same JSON the apps send, e.g. '{"op":"info","path":"a.pdf"}'
//!   pdfmark run -                     reads the request from standard input
//!
//! Prints the JSON answer. Exits with 1 when the answer has "ok": false.

use std::io::Read;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let code = match args.first().map(String::as_str) {
        Some("about") => {
            println!("{}", serde_json::to_string_pretty(&pdfmark_core::about()).unwrap());
            0
        }
        Some("run") => {
            let text = match args.get(1).map(String::as_str) {
                Some("-") | None => {
                    let mut s = String::new();
                    let _ = std::io::stdin().read_to_string(&mut s);
                    s
                }
                Some(t) => t.to_string(),
            };
            let answer = pdfmark_core::run_json(&text);
            println!("{}", serde_json::to_string_pretty(&answer).unwrap());
            if answer["ok"].as_bool() == Some(true) {
                0
            } else {
                1
            }
        }
        _ => {
            eprintln!("usage: pdfmark about | run '<json request>' | run -");
            2
        }
    };
    std::process::exit(code);
}
