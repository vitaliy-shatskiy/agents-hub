/** Mirrors the hub's `SiteHosting.ReturnPath` (D122): a path of this site (one leading `/`, not `//` or `/\`, no
 * control character), otherwise `/tasks`. */
export function returnPath(asked: string | null | undefined): string {
  return typeof asked === "string" && asked.startsWith("/") && asked[1] !== "/" && asked[1] !== "\\" && !/\p{Cc}/u.test(asked) ? asked : "/tasks";
}
