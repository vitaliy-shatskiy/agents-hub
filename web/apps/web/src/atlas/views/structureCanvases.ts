import type { AtlasCanvases } from "../types";
import { DataModelView } from "./DataModelView";
import { DeploymentView } from "./DeploymentView";
import { ProjectView } from "./ProjectView";

export const structureCanvases: AtlasCanvases = { project: ProjectView, "data-model": DataModelView, deployment: DeploymentView };
