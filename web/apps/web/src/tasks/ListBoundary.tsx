// A class component: React has no function-component error boundary.
import { Component, type ErrorInfo, type ReactNode } from "react";
import { HubUnreachable } from "@agentshub/core/relay/environment";
import { Button } from "../ui/Button";
import { InlineStatus } from "../ui/ui";
import { t } from "@agentshub/core/i18n/t";
import { reachable } from "../state";
import { onReachableAgain, onSignIn } from "./afterSignIn";
import { Attempt } from "./card/attempt";

interface Props {
  children: ReactNode;
  resetKey: string;
  name: string;
  failed: string;
}

/** Reads again after a sign-in and once the hub answers again. A read cut by an unreachable hub is the banner's to
 * report, so it is not logged. */
export class ListBoundary extends Component<Props, { error: unknown; key: string; attempt: number }> {
  state = { error: null as unknown, key: this.props.resetKey, attempt: 0 };
  static getDerivedStateFromError(error: unknown) {
    return { error };
  }
  static getDerivedStateFromProps(p: Props, s: { error: unknown; key: string }) {
    return p.resetKey !== s.key ? { error: null, key: p.resetKey } : null;
  }
  componentDidCatch(error: unknown, info: ErrorInfo) {
    if (!(error instanceof HubUnreachable)) {
      console.error(this.props.name, error, info.componentStack);
      return;
    }
    // The hub may have come back before this failure arrived: marked unreachable, so its next answer sets it
    // reachable and reads the list again.
    reachable.set(false);
  }
  private stops: (() => void)[] = [];
  /** A new fetchKey: Relay keeps a failed read's error. */
  private retry = () => this.setState((s) => ({ error: null, attempt: s.attempt + 1 }));
  private retryFailed = () => {
    if (this.state.error !== null) this.retry();
  };
  componentDidMount() {
    this.stops = [onSignIn(this.retryFailed), onReachableAgain(this.retryFailed)];
  }
  componentWillUnmount() {
    for (const stop of this.stops) stop();
  }
  render() {
    if (this.state.error === null) return <Attempt.Provider value={this.state.attempt}>{this.props.children}</Attempt.Provider>;
    return (
      <div className="flex items-center gap-2">
        <InlineStatus tone="error">{this.props.failed}</InlineStatus>
        <Button small onClick={this.retry}>
          {t("common.retry")}
        </Button>
      </div>
    );
  }
}
