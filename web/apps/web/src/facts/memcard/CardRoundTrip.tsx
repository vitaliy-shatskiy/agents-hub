import { WriteButton } from "../../shell/WriteButton";
import { useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { commit, reasonOf } from "../../tasks/BulkBar";
import { ConflictField, type ConflictChoice } from "../../ui/ConflictField";
import { Banner, InlineStatus } from "../../ui/ui";
import type { CardFileData } from "./CardFileView";
import type { CardRoundTripReadMutation } from "./__generated__/CardRoundTripReadMutation.graphql";

const readMutation = graphql`
  mutation CardRoundTripReadMutation($card: ID!, $scope: FactScopeInput!) {
    readCardFile(card: $card, scope: $scope) {
      changed
      file {
        sha256
        equal
        generated
      }
    }
  }
`;

export interface CardReadResult {
  changed: boolean;
  equal: boolean;
  sha256: string | null;
  generated: string;
}

const asLines = (text: string) => {
  // The generated side drops the BOM too.
  const lines = text.replace(/^\uFEFF/, "").split(/\r\n|\n/);
  if (lines.length > 1 && lines[lines.length - 1] === "") lines.pop();
  return lines.join("\n");
};

/** Keeping the facts would overwrite a hand edit or the truth, so it stays disabled. A forced read that took
 * nothing in cannot fix the card: its button gives way to the reason until the bytes change. */
const bomBytes = [0xef, 0xbb, 0xbf];
const hasBom = (b: Uint8Array) => b.length >= 3 && bomBytes.every((x, i) => b[i] === x);

export function bomOnlyDifference(fileBytes: Uint8Array, generated: string): boolean {
  const gen = new TextEncoder().encode(generated);
  if (hasBom(gen) === hasBom(fileBytes)) return false;
  const a = hasBom(fileBytes) ? fileBytes.subarray(3) : fileBytes;
  const b = hasBom(gen) ? gen.subarray(3) : gen;
  return a.length === b.length && a.every((x, i) => x === b[i]);
}

export function CardRoundTrip({ file, theirs, bytes, scope, stuck, onRead }: { file: CardFileData; theirs: string; bytes: Uint8Array; scope: { project?: string; org?: string }; stuck: boolean; onRead: (r: CardReadResult) => void }) {
  const env = useRelayEnvironment();
  const [choice, setChoice] = useState<ConflictChoice | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const fileOwned = file.card.owner === "FILE";
  const take = t(fileOwned ? "facts.memcard.importAgain" : "facts.memcard.takeFile");
  const diff = file.firstDifference;

  const apply = () => {
    setBusy(true);
    setError(null);
    commit<CardRoundTripReadMutation>(env, readMutation, { card: file.card.id, scope }).then(
      (r) => {
        setBusy(false);
        onRead({ changed: r.readCardFile.changed, equal: r.readCardFile.file.equal, sha256: r.readCardFile.file.sha256?.toLowerCase() ?? null, generated: r.readCardFile.file.generated });
      },
      (e) => {
        setBusy(false);
        setError(reasonOf(e));
      },
    );
  };

  return (
    <div className="flex flex-col gap-2 px-3">
      <Banner tone="warning">{bomOnlyDifference(bytes, file.generated) ? t("facts.memcard.bomOnly") : diff ? t("facts.memcard.differsBanner", { line: diff.line, reason: diff.reason }) : t("facts.memcard.differsPlain")}</Banner>
      {diff && <p className="ah-mono">{t("facts.memcard.firstDifference", { line: diff.line, expected: diff.expected, actual: diff.actual })}</p>}
      <ConflictField
        field={t("facts.memcard.roundTrip")}
        mine={asLines(file.generated)}
        theirs={theirs}
        mineBy={{ who: t("facts.memcard.hub"), kind: "agent" }}
        theirsBy={{ who: file.card.realPath, kind: "owner" }}
        text
        choice={choice}
        onChoice={setChoice}
        only="theirs"
        onlyWhy={t(fileOwned ? "facts.memcard.keepWhyFile" : "facts.memcard.keepWhyHub")}
        labels={{ mine: t("facts.memcard.generated"), theirs: t("facts.memcard.onDisk"), keepMine: t("facts.memcard.keepFacts"), takeTheirs: take }}
      />
      {stuck ? (
        <InlineStatus tone="info">{t("facts.memcard.stuck", { reason: diff?.reason ?? "", line: diff?.line ?? "" })}</InlineStatus>
      ) : (
        <>
          <p>{t(fileOwned ? "facts.memcard.takeEffectFile" : "facts.memcard.takeEffectHub")}</p>
          <div>
            <WriteButton variant="primary" disabled={choice !== "theirs" || busy} onClick={apply}>
              {take}
            </WriteButton>
          </div>
        </>
      )}
      {busy && <InlineStatus busy>{t("facts.memcard.reading")}</InlineStatus>}
      {error && <InlineStatus tone="error">{t("facts.memcard.readFailed", { reason: error })}</InlineStatus>}
    </div>
  );
}
