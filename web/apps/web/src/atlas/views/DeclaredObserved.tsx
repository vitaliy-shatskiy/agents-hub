import { deployAttrs } from "@agentshub/core/atlas/attrs";
import type { AtlasNode } from "@agentshub/core/atlas/views";
import { t } from "@agentshub/core/i18n/t";
import { Chip } from "../../ui/Chip";
import { factsOf } from "./nodeNotes";

const words = factsOf;

export function DeclaredObserved({ node }: { node: AtlasNode }) {
  const r = deployAttrs(node.attrs);
  if (!r.ok) return null;
  const declared = words(r.value.declared);
  const installed = words(r.value.installed);
  const observed = words(r.value.observed);
  const facts = [...new Set([...Object.keys(declared), ...Object.keys(observed)])].sort();
  return (
    <div data-declared-observed="">
      <h4 className="ah-rule-title">{t("atlasProject.deploy.declaredObserved")}</h4>
      {facts.length === 0 && (
        <p className="ah-secondary" data-no-facts="">
          {t("atlasProject.deploy.noFacts")}
        </p>
      )}
      {facts.length > 0 && (
        <dl className="ah-props">
          {facts.map((f) => (
            <div key={f} data-fact={f} style={{ display: "contents" }}>
              <dt>{f === "" ? (r.value.fact ?? t("atlasProject.deploy.value")) : f}</dt>
              <dd className="ah-atlas__vals">
                {declared[f] !== undefined && observed[f] !== undefined && declared[f] !== observed[f] ? (
                  <>
                    <span className="ah-mono">{observed[f]}</span>
                    <Chip tone="error" icon="warning">
                      {t("atlasProject.deploy.declaredWas", { value: declared[f] })}
                    </Chip>
                  </>
                ) : (
                  <>
                    <span className="ah-mono">{declared[f] ?? t("atlasProject.deploy.nothingDeclares")}</span>
                    <span className="ah-mono">{observed[f] ?? t("atlasProject.deploy.notObserved")}</span>
                  </>
                )}
                {installed[f] !== undefined && installed[f] !== declared[f] && <span className="ah-mono">{t("atlasProject.deploy.installed", { value: installed[f] })}</span>}
              </dd>
            </div>
          ))}
        </dl>
      )}
    </div>
  );
}
