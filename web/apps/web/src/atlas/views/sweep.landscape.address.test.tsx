// @vitest-environment jsdom
import { afterEach, vi } from "vitest";
import { resetPage } from "../../testing/atlasSweep";
import { sweepAddress } from "../../testing/atlasSweepViews";

vi.mock("../../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

afterEach(resetPage);

sweepAddress(import.meta.filename);
