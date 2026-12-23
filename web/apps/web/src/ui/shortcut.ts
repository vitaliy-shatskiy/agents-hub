/** Shortcuts matched in any keyboard layout. */
const usSymbols: Readonly<Record<string, readonly [string, string]>> = {
  Backquote: ["`", "~"],
  Minus: ["-", "_"],
  Equal: ["=", "+"],
  BracketLeft: ["[", "{"],
  BracketRight: ["]", "}"],
  Backslash: ["\\", "|"],
  Semicolon: [";", ":"],
  Quote: ["'", '"'],
  Comma: [",", "<"],
  Period: [".", ">"],
  Slash: ["/", "?"],
};
const usShiftedDigits = ")!@#$%^&*(";

function usChar(code: string, shift: boolean): string | null {
  const letter = /^Key([A-Z])$/.exec(code);
  if (letter) return letter[1]!.toLowerCase();
  const digit = /^Digit([0-9])$/.exec(code);
  if (digit) return shift ? usShiftedDigits[Number(digit[1])]! : digit[1]!;
  const sym = usSymbols[code];
  return sym ? sym[shift ? 1 : 0] : null;
}

interface LayoutMap {
  get: (code: string) => string | undefined;
}
const sampleLetters = ["KeyA", "KeyE", "KeyS", "KeyF"];
const ascii = /^[\x20-\x7e]$/;
/** Diacritics included (ı, ł): such a layout keeps the ASCII rule. */
const latinLetter = /^\p{Script=Latin}$/u;
/** null while unknown (no Keyboard Map API: Firefox, an insecure context). */
let nonLatin: boolean | null = null;
let reading: Promise<void> | null = null;

/** `pressedKey` starts a read on each call, so a layout switch is seen from the next key on. */
export function readKeyboardLayout(): Promise<void> {
  watchSwitches();
  if (reading) return reading;
  const kb = (globalThis.navigator as { keyboard?: { getLayoutMap?: () => Promise<LayoutMap> } } | undefined)?.keyboard;
  if (typeof kb?.getLayoutMap !== "function") return Promise.resolve();
  reading = kb
    .getLayoutMap()
    .then(
      (map) => {
        const letters = sampleLetters.map((c) => map.get(c)).filter((c): c is string => typeof c === "string" && /^\p{L}$/u.test(c));
        if (letters.length > 0) nonLatin = !letters.every((c) => latinLetter.test(c));
      },
      () => undefined,
    )
    .finally(() => void (reading = null));
  return reading;
}

let watching = false;
/** A layout switch fires no event: the map is read again after every key release and when the window regains
 * focus. */
function watchSwitches(): void {
  if (watching || typeof window === "undefined") return;
  watching = true;
  const again = () => void readKeyboardLayout();
  window.addEventListener("keyup", again, true);
  window.addEventListener("focus", again);
}

export function forgetKeyboardLayout(): void {
  nonLatin = null;
  reading = null;
}

/** The typed character if it is one of `keys`; else, on a non-Latin layout or for a key typing no ASCII, what the
 * physical key types on the US layout. On a Latin layout the printable character decides alone. */
export function pressedKey<K extends string>(e: { key: string; code?: string; shiftKey?: boolean }, keys: readonly K[]): K | null {
  void readKeyboardLayout();
  // A letter tells the layout at once. Only a letter counts: Dvorak types "." on the US E key and is Latin.
  if (e.code && /^Key[A-Z]$/.test(e.code) && /^\p{L}$/u.test(e.key)) nonLatin = !latinLetter.test(e.key);
  const typed = e.key.length === 1 ? e.key.toLowerCase() : e.key;
  if ((keys as readonly string[]).includes(typed)) return typed as K;
  // A Latin layout's own character decides alone: AZERTY Ctrl+Z sits on the US W key and is no Ctrl+W.
  if (ascii.test(e.key) && nonLatin !== true) return null;
  const us = e.code ? usChar(e.code, e.shiftKey === true) : null;
  return us !== null && (keys as readonly string[]).includes(us) ? (us as K) : null;
}
