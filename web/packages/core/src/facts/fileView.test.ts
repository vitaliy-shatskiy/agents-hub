import { createHash } from "node:crypto";
import { describe, expect, it } from "vitest";
import { decodeCardFile, sha256Hex, verifyCardFile } from "./fileView";

const b64 = (bytes: number[]) => btoa(String.fromCharCode(...bytes));
const utf8 = (s: string) => [...new TextEncoder().encode(s)];

describe("decodeCardFile", () => {
  it("keeps a BOM and CRLF as facts about the file", () => {
    const f = decodeCardFile(b64([0xef, 0xbb, 0xbf, 0x61, 0x0d, 0x0a, 0x62, 0x0d, 0x0a]));
    expect(f).toMatchObject({ bom: true, lineEnding: "crlf", finalNewline: true, lines: ["a", "b"] });
    expect(f.bytes.length).toBe(9);
  });
  it("mixed endings and no final newline", () => expect(decodeCardFile(b64([0x61, 0x0a, 0x62, 0x0d, 0x0a, 0x63]))).toMatchObject({ lineEnding: "mixed", finalNewline: false, lines: ["a", "b", "c"] }));
  it("not UTF-8: no text, the bytes kept", () => {
    const f = decodeCardFile(b64([0xff, 0xfe, 0x00]));
    expect(f.text).toBeNull();
    expect([...f.bytes]).toEqual([0xff, 0xfe, 0x00]);
  });
  it("LF only, a NUL and a lone CR stay in their lines", () => expect(decodeCardFile(b64([0x61, 0x00, 0x0a, 0x62, 0x0d, 0x63, 0x0a]))).toMatchObject({ lineEnding: "lf", finalNewline: true, lines: ["a\u0000", "b\rc"] }));
  it("no line break at all", () => expect(decodeCardFile(b64(utf8("one")))).toMatchObject({ lineEnding: "none", finalNewline: false, lines: ["one"] }));
  it("an empty file", () => expect(decodeCardFile("")).toMatchObject({ text: "", lineEnding: "none", finalNewline: false, lines: [], bom: false }));
  it("a trailing space, a tab and a blank last line are kept", () => expect(decodeCardFile(b64(utf8("a \t\n\n"))).lines).toEqual(["a \t", ""]));
  it("the BOM plus the text give back the bytes", () => {
    const bytes = [0xef, 0xbb, 0xbf, ...utf8("ü\r\nx")];
    const f = decodeCardFile(b64(bytes));
    expect(f.text).toBe("ü\r\nx");
    expect([...(f.bom ? [0xef, 0xbb, 0xbf] : []), ...utf8(f.text!)]).toEqual(bytes);
  });
  it("text that is not base64 throws", () => expect(() => decodeCardFile("not base64!")).toThrow());
  it("two BOMs: one is the file's, the second is kept as text", () => {
    const f = decodeCardFile(b64([0xef, 0xbb, 0xbf, 0xef, 0xbb, 0xbf, 0x61]));
    expect(f).toMatchObject({ bom: true, text: "﻿a", lines: ["﻿a"] });
    expect(f.bytes.length).toBe(7);
  });
});

describe("sha256Hex", () => {
  it("lower hex of node's hash", async () => {
    const bytes = new Uint8Array([0xef, 0xbb, 0xbf, 0x61, 0x0d, 0x0a, 0x00]);
    expect(await sha256Hex(bytes)).toBe(createHash("sha256").update(bytes).digest("hex"));
  });
});

describe("verifyCardFile", () => {
  it("a hash that is not of these bytes is refused", async () => expect((await verifyCardFile(b64([0x61]), "00".repeat(32))).ok).toBe(false));
  it("the hash of these bytes passes", async () => expect((await verifyCardFile(b64([0x61]), "ca978112ca1bbdcafac231b39a23dc4da786eff8147c4e72b9807785afee48bb")).ok).toBe(true));
  it("a payload that is not base64 is refused, never thrown", async () => expect(await verifyCardFile("not base64!", "00".repeat(32))).toEqual({ ok: false, got: "" }));
  it("an upper-case hash passes", async () => expect((await verifyCardFile(b64([0x61]), "CA978112CA1BBDCAFAC231B39A23DC4DA786EFF8147C4E72B9807785AFEE48BB")).ok).toBe(true));
  it("a mismatch names the hash of what arrived", async () =>
    expect(await verifyCardFile(b64([0x61]), "ca978112ca1bbdcafac231b39a23dc4da786eff8147c4e72b9807785afee48bc")).toEqual({ ok: false, got: "ca978112ca1bbdcafac231b39a23dc4da786eff8147c4e72b9807785afee48bb" }));
});
