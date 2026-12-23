import { renderView, type ViewInput } from "./render";

/**
 * `node atlas-view.mjs`: stdin = ViewInput JSON, stdout = TOON and one Mermaid diagram. Exit 0 printed; 1 the input is
 * unreadable or the view cannot be derived.
 */
async function main(): Promise<number> {
  const chunks: Buffer[] = [];
  for await (const c of process.stdin) chunks.push(c as Buffer);
  let input: ViewInput;
  try {
    input = JSON.parse(Buffer.concat(chunks).toString("utf8")) as ViewInput;
  } catch (e) {
    process.stderr.write(`atlas-view: the input is no JSON: ${(e as Error).message}\n`);
    return 1;
  }
  try {
    process.stdout.write(renderView(input));
    return 0;
  } catch (e) {
    process.stderr.write(`atlas-view: ${(e as Error).message}\n`);
    return 1;
  }
}

process.exitCode = await main();
