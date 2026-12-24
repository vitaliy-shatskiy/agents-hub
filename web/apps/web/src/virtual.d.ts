declare module "virtual:ah-icons" {
  /** name -> native size -> [fill, svg markup] (build/plugins.ts). */
  const icons: Record<string, Record<string, [string, string]>>;
  export default icons;
}
