// @vitest-environment jsdom
import { afterEach, vi } from "vitest";
import { resetPage } from "../../testing/atlasSweep";
import { sweepSelection } from "../../testing/atlasSweepViews";

vi.mock("../../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

afterEach(resetPage);

sweepSelection(import.meta.filename);
