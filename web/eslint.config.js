// ESLint flat config for the web workspace. Typed rules run against TypeScript 6 (root devDependency):
// typescript-eslint has no stable TypeScript 7 API yet, while the packages' own tsc gate stays on 7.
import js from "@eslint/js";
import { defineConfig, globalIgnores } from "eslint/config";
import prettier from "eslint-config-prettier";
import reactHooks from "eslint-plugin-react-hooks";
import globals from "globals";
import tseslint from "typescript-eslint";

const root = import.meta.dirname;

// TEMPORARY: rules whose findings are not fixed yet run at warn; a rule that reaches 0 moves back to error.
// The warning budget is the `--max-warnings` number of the root `lint` script (web/package.json): the total may never
// grow, and whoever fixes findings lowers that number to the new count.
// Nothing here is off; no rule outside this block is at warn.
const temporaryWarnings = [
  {
    rules: {
      complexity: ["warn", 15],
      "max-lines": ["warn", { max: 500, skipBlankLines: true, skipComments: true }],
    },
  },
  {
    // typed rules: TypeScript files only (JavaScript runs without type information)
    files: ["**/*.{ts,tsx}"],
    rules: {
      "@typescript-eslint/no-base-to-string": "warn", // String() of an unknown
      "@typescript-eslint/prefer-promise-reject-errors": "warn",
    },
  },
  {
    files: ["apps/web/src/**/*.{ts,tsx}"],
    rules: {
      "react-hooks/refs": "warn",
      "react-hooks/exhaustive-deps": "warn",
      "react-hooks/set-state-in-effect": "warn",
      "react-hooks/immutability": "warn",
      "react-hooks/globals": "warn",
      "react-hooks/static-components": "warn",
      "react-hooks/preserve-manual-memoization": "warn",
      "react-hooks/use-memo": "warn",
    },
  },
];

export default defineConfig(
  globalIgnores(["**/node_modules/", "**/dist/", "**/__generated__/", "**/__golden__/", "**/__screens__/", "**/playwright-report/", "**/test-results/", "apps/web/src/design/", "design-system/"]),
  { linterOptions: { reportUnusedDisableDirectives: "error" } },
  js.configs.recommended,
  tseslint.configs.recommendedTypeChecked,
  {
    languageOptions: {
      parserOptions: {
        projectService: { allowDefaultProject: ["packages/core/vitest.*.config.ts"] },
        tsconfigRootDir: root,
      },
    },
  },
  {
    // core's tsconfig.json leaves tests and fixtures out; tsconfig.test.json is the project that holds them.
    files: ["packages/core/src/**/*.test.ts", "packages/core/src/**/testing/**/*.ts"],
    languageOptions: {
      parserOptions: { projectService: false, project: "./packages/core/tsconfig.test.json", tsconfigRootDir: root },
    },
  },
  {
    files: ["**/*.{js,mjs,cjs}"],
    extends: [tseslint.configs.disableTypeChecked],
    languageOptions: { globals: { ...globals.node, ...globals.browser } },
    // disableTypeChecked turns the typed require-await off here; the core rule covers JavaScript
    rules: { "require-await": "error" },
  },
  {
    // classic scripts: the theme loader before first paint, and the DevTools paste the specs evaluate as text
    files: ["apps/web/public/**/*.js", "apps/web/e2e/**/*.devtools.js"],
    languageOptions: { sourceType: "script", globals: globals.browser },
  },
  {
    files: ["apps/web/src/**/*.{ts,tsx}"],
    extends: [reactHooks.configs.flat.recommended],
    languageOptions: { globals: globals.browser },
    // the plugin's recommended set ships these at warn; every rule here runs at error
    rules: { "react-hooks/exhaustive-deps": "error", "react-hooks/incompatible-library": "error", "react-hooks/unsupported-syntax": "error" },
  },
  {
    rules: {
      complexity: ["error", 15],
      "max-lines": ["error", { max: 500, skipBlankLines: true, skipComments: true }],
      "max-depth": ["error", 4],
      // a `_` name says "unused on purpose": a rest sibling that drops a key, a parameter a signature needs
      "@typescript-eslint/no-unused-vars": ["error", { argsIgnorePattern: "^_", varsIgnorePattern: "^_", caughtErrorsIgnorePattern: "^_", ignoreRestSiblings: true }],
    },
  },
  {
    // A wait for what must happen never fails because the machine is busy: the library's own limit is 30 s (src/test-setup.ts).
    files: ["**/*.test.{ts,tsx}"],
    rules: {
      "no-restricted-syntax": [
        "error",
        { selector: "Property[key.name='timeout'][value.type='Literal'][value.value<30000]", message: "a wait below 30 s fails on a busy machine: leave the timeout out, or test a deadline on fake timers" },
        { selector: "CallExpression[callee.object.name='vi'][callee.property.name=/^wait(For|Until)$/][arguments.length=1]", message: "vi.waitFor gives up after 1 s: pass { timeout: 30_000 }, or use waitFor of @testing-library/react" },
      ],
    },
  },
  {
    // Playwright reads a test's fixtures from its first parameter's destructuring, so a test without fixtures writes `{}`
    files: ["apps/web/e2e/**/*.ts"],
    rules: { "no-empty-pattern": ["error", { allowObjectPatternsAsParameters: true }] },
  },
  ...temporaryWarnings,
  prettier,
);
