import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { RelayEnvironmentProvider } from "react-relay";
import { createEnvironment, HubUnreachable } from "@agentshub/core/relay/environment";
import { App } from "./routes";
import { reachable, session, signInStamp, unauthorized } from "./state";
import { probeHub } from "./shell/Shell";
import { applyTheme, storedTheme } from "./shell/theme";
import { writeRefused } from "./shell/readOnly";
import { readKeyboardLayout } from "./ui/shortcut";
import "./styles.css";
import "./shell/shell.css";

applyTheme(storedTheme());
// Read before the first key press: on some layouts the US "/" key types another character.
void readKeyboardLayout();

// React Aria injects an inline <style> unless an element with this id exists, and the CSP refuses inline styles. The
// rule lives in shell.css.
const pressableStyle = document.createElement("meta");
pressableStyle.id = "react-aria-pressable-style";
document.head.append(pressableStyle);

const environment = createEnvironment({
  fetch: (input, init) => window.fetch(input, init),
  wsUrl: `${window.location.protocol === "https:" ? "wss" : "ws"}://${window.location.host}/graphql`,
  persisted: import.meta.env.PROD,
  onUnauthorized: unauthorized,
  onReadOnly: writeRefused,
  stamp: signInStamp,
  onConnection: (state) => (state === "connected" ? reachable.set(true) : probeHub()),
  connectable: { now: () => session.get() === "signedIn", subscribe: session.subscribe },
});

// React logs every error a boundary catches; a read cut by an unreachable hub is the banner's to report.
const onCaughtError = (error: unknown) => {
  if (!(error instanceof HubUnreachable)) console.error(error);
};

createRoot(document.getElementById("root")!, { onCaughtError }).render(
  <StrictMode>
    <RelayEnvironmentProvider environment={environment}>
      <App />
    </RelayEnvironmentProvider>
  </StrictMode>,
);
