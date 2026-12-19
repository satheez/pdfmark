// Pdfmark's PDF engine, as the Mac and Windows apps see it. Every call takes and returns JSON text
// (UTF-8). Free every returned string with pdfmark_free. Safe to call from many threads.
#ifndef PDFMARK_H
#define PDFMARK_H

#ifdef __cplusplus
extern "C" {
#endif

// {"ok":true,"version":"0.1.0","ops":[...]}
char *pdfmark_version(void);

// One job: {"op":"merge","inputs":[...],"output":"/out.pdf"} and so on (see docs/ENGINE.md).
// The answer always has "ok"; failures are {"ok":false,"error":"code","detail":"..."}.
char *pdfmark_run(const char *request_json);

void pdfmark_free(char *s);

#ifdef __cplusplus
}
#endif

#endif
