/**
 * A card file's bytes; `text` is UTF-8 without the BOM (null if not UTF-8). CRLF and LF end lines, a lone CR does not,
 * as in the server's `CardParser`.
 */
export interface DecodedFile {
  bytes: Uint8Array;
  text: string | null;
  bom: boolean;
  lineEnding: "lf" | "crlf" | "mixed" | "none";
  finalNewline: boolean;
  lines: string[];
}

function fromBase64(base64: string): Uint8Array<ArrayBuffer> {
  const binary = atob(base64);
  const bytes = new Uint8Array(new ArrayBuffer(binary.length));
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  return bytes;
}

/** Decodes the base64 the server sent; throws on text that is not base64. Never alters a byte: a BOM, CRLF, mixed
 * endings, no final newline and a NUL are kept and reported. */
export function decodeCardFile(base64: string): DecodedFile {
  const bytes = fromBase64(base64);
  const bom = bytes.length >= 3 && bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf;
  let crlf = 0;
  let lf = 0;
  for (let i = 0; i < bytes.length; i++) {
    if (bytes[i] !== 0x0a) continue;
    if (i > 0 && bytes[i - 1] === 0x0d) crlf++;
    else lf++;
  }
  const lineEnding = crlf > 0 && lf > 0 ? "mixed" : crlf > 0 ? "crlf" : lf > 0 ? "lf" : "none";
  const finalNewline = bytes.length > 0 && bytes[bytes.length - 1] === 0x0a;
  let text: string | null;
  try {
    text = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(bom ? bytes.subarray(3) : bytes);
  } catch {
    text = null; // not UTF-8: the bytes and their hash are still shown, the text is not
  }
  let lines: string[] = [];
  if (text !== null && text.length > 0) {
    lines = text.split(/\r\n|\n/);
    if (finalNewline) lines.pop();
  }
  return { bytes, text, bom, lineEnding, finalNewline, lines };
}

/** The SHA-256 of the bytes in lower-case hex, as the server's `MemoryFiles.Hash` writes it. */
export async function sha256Hex(bytes: Uint8Array): Promise<string> {
  const copy = new Uint8Array(new ArrayBuffer(bytes.length));
  copy.set(bytes);
  const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", copy));
  return Array.from(digest, (b) => b.toString(16).padStart(2, "0")).join("");
}

/** The file view's gate: the text is shown only when the hash of the bytes received equals the server's hash
 * (compared case-insensitively); otherwise `got` is the hash of what arrived, "" when it was not base64. Never throws
 * on the payload. */
export async function verifyCardFile(base64: string, sha256: string): Promise<{ ok: true; file: DecodedFile } | { ok: false; got: string }> {
  let file: DecodedFile;
  try {
    file = decodeCardFile(base64);
  } catch {
    return { ok: false, got: "" };
  }
  const got = await sha256Hex(file.bytes);
  return got === sha256.toLowerCase() ? { ok: true, file } : { ok: false, got };
}
