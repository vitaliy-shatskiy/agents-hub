import { createContext } from "react";

/** Relay keeps a failed read's error, so a retry reads with a new fetchKey. 0 is the first read. */
export const Attempt = createContext(0);

export const readOptions = (attempt: number) => (attempt === 0 ? ({ fetchPolicy: "store-or-network" } as const) : ({ fetchPolicy: "network-only", fetchKey: attempt } as const));
