//! Page ranges as people type them: "1-3, 5, 8-", "all", "odd", "even", "last", "2-last".
//! Pages count from 1. The apps use this to check what someone typed before they press Save.

use crate::error::{Error, Result};

/// One range, first and last page included, both counted from 1.
pub type Range = (u32, u32);

/// Parses `text` for a document with `count` pages. Each comma (or semicolon) separated part is one
/// range, kept in the order typed. Spaces are ignored. "8-" means page 8 to the end, "-3" means 1 to 3.
pub fn parse(text: &str, count: u32) -> Result<Vec<Range>> {
    if count == 0 {
        return Err(Error::pages("the document has no pages"));
    }
    let cleaned: String = text.chars().filter(|c| !c.is_whitespace()).collect::<String>().to_lowercase();
    // Dashes people paste from word processors.
    let cleaned = cleaned.replace(['–', '—', '‒', '−'], "-");
    if cleaned.is_empty() {
        return Err(Error::pages("empty"));
    }
    let mut out = Vec::new();
    for part in cleaned.split([',', ';']) {
        if part.is_empty() {
            continue;
        }
        match part {
            "all" => out.push((1, count)),
            "odd" => out.extend((1..=count).step_by(2).map(|p| (p, p))),
            "even" => out.extend((2..=count).step_by(2).map(|p| (p, p))),
            _ => out.push(parse_one(part, count)?),
        }
    }
    if out.is_empty() {
        return Err(Error::pages("empty"));
    }
    Ok(out)
}

fn page_number(s: &str, count: u32) -> Result<u32> {
    if s == "last" || s == "end" {
        return Ok(count);
    }
    let n: u32 = s.parse().map_err(|_| Error::pages(format!("'{s}' is not a page number")))?;
    if n == 0 || n > count {
        return Err(Error::pages(format!("page {n} is outside 1-{count}")));
    }
    Ok(n)
}

fn parse_one(part: &str, count: u32) -> Result<Range> {
    match part.split_once('-') {
        None => {
            let p = page_number(part, count)?;
            Ok((p, p))
        }
        Some((a, b)) => {
            let first = if a.is_empty() { 1 } else { page_number(a, count)? };
            let last = if b.is_empty() { count } else { page_number(b, count)? };
            if first > last {
                return Err(Error::pages(format!("{first}-{last} runs backwards")));
            }
            Ok((first, last))
        }
    }
}

/// Every page the ranges name, in order, repeats kept.
pub fn pages(ranges: &[Range]) -> Vec<u32> {
    ranges.iter().flat_map(|&(a, b)| a..=b).collect()
}

/// Chunks of `every` pages: 1-n, n+1-2n, … The last chunk may be shorter.
pub fn every(count: u32, every: u32) -> Result<Vec<Range>> {
    if every == 0 {
        return Err(Error::pages("every 0 pages"));
    }
    if count == 0 {
        return Err(Error::pages("the document has no pages"));
    }
    Ok((1..=count)
        .step_by(every as usize)
        .map(|a| (a, (a + every - 1).min(count)))
        .collect())
}

/// How a list of pages reads back to a person: [1,2,3,5,7,8] → "1-3, 5, 7-8".
pub fn describe(pages: &[u32]) -> String {
    let mut parts = Vec::new();
    let mut i = 0;
    while i < pages.len() {
        let start = pages[i];
        let mut end = start;
        while i + 1 < pages.len() && pages[i + 1] == end + 1 {
            i += 1;
            end = pages[i];
        }
        parts.push(if start == end {
            start.to_string()
        } else {
            format!("{start}-{end}")
        });
        i += 1;
    }
    parts.join(", ")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn typed_ranges() {
        assert_eq!(parse("1-3, 5, 8-", 10).unwrap(), vec![(1, 3), (5, 5), (8, 10)]);
        assert_eq!(parse(" -2 ;last", 4).unwrap(), vec![(1, 2), (4, 4)]);
        assert_eq!(parse("2–last", 4).unwrap(), vec![(2, 4)]);
        assert_eq!(parse("odd", 5).unwrap(), vec![(1, 1), (3, 3), (5, 5)]);
        assert_eq!(parse("ALL", 3).unwrap(), vec![(1, 3)]);
        assert!(parse("0", 3).is_err());
        assert!(parse("4", 3).is_err());
        assert!(parse("3-1", 3).is_err());
        assert!(parse("a", 3).is_err());
        assert!(parse(" , ", 3).is_err());
    }

    #[test]
    fn chunks_and_description() {
        assert_eq!(every(7, 3).unwrap(), vec![(1, 3), (4, 6), (7, 7)]);
        assert_eq!(describe(&[1, 2, 3, 5, 7, 8]), "1-3, 5, 7-8");
        assert_eq!(pages(&[(1, 2), (2, 3)]), vec![1, 2, 2, 3]);
    }
}
