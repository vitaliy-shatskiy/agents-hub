import type { TableColIn, TableIn, TableLayoutInput, TableRefIn } from "../tables";
import { mulberry32 } from "./graphs";

const pk = (name: string, type = "bigint"): TableColIn => ({ name, type, key: "pk" });
const fk = (name: string, type = "bigint"): TableColIn => ({ name, type, key: "fk" });
const col = (name: string, type: string): TableColIn => ({ name, type });
const ref = (id: string, from: string, fromColumn: string, to: string, soft = false): TableRefIn => ({ id, from, fromColumn, to, soft });

/** The fields every table fixture shares: 1920 x 1080, 40 lines, 12 rows. */
export const tableBase = (): Omit<TableLayoutInput, "tables" | "refs"> => ({ viewport: { width: 1920, height: 1080 }, edgeCap: 40, maxRows: 12 });

/**
 * The AgentsHub.Memory tables in schema order, with stand-ins for other modules' tables; ids without a constraint are
 * soft references.
 */
export function memoryModule(): TableLayoutInput {
  const tables: TableIn[] = [
    {
      id: "mem_Card",
      name: "mem_Card",
      columns: [
        pk("Id"),
        fk("OrgId"),
        col("HeldFromOrgId", "bigint"),
        col("Slug", "text"),
        col("Type", "text"),
        col("Description", "text"),
        col("BodyPlan", "text"),
        col("ContentHash", "text"),
        col("FrontmatterRaw", "text"),
        col("RealPath", "text"),
        col("ImportedAt", "bigint"),
        col("IsArchived", "boolean"),
        col("Revision", "bigint"),
      ],
    },
    {
      id: "mem_CardFact",
      name: "mem_CardFact",
      columns: [pk("Id"), fk("CardId"), fk("FactId"), fk("OrgId"), col("Ordinal", "integer"), col("TextVariant", "text"), col("WhyVariant", "text"), col("HowVariant", "text"), col("IsRemoved", "boolean"), col("Revision", "bigint")],
    },
    { id: "mem_CardVisibility", name: "mem_CardVisibility", columns: [pk("Id"), fk("CardId"), fk("DirectoryId"), fk("OrgId"), col("FileName", "text"), col("IsRemoved", "boolean"), col("Revision", "bigint")] },
    {
      id: "mem_Fact",
      name: "mem_Fact",
      columns: [
        pk("Id"),
        fk("OrgId"),
        col("ProjectId", "bigint"),
        col("MergedIntoId", "bigint"),
        col("SupersedesId", "bigint"),
        col("Text", "text"),
        col("Why", "text"),
        col("HowToApply", "text"),
        col("Kind", "text"),
        col("Type", "text"),
        col("NormalizedHash", "text"),
        col("SourceKind", "text"),
        col("SourceRef", "text"),
        col("CheckId", "text"),
        col("CheckArgs", "text"),
        col("CheckedAt", "bigint"),
        col("CreatedAt", "bigint"),
        col("UpdatedAt", "bigint"),
        col("ValidFrom", "bigint"),
        col("ValidTo", "bigint"),
        col("VerifiedAt", "bigint"),
        col("IsStale", "boolean"),
        col("StaleAt", "bigint"),
        col("StaleReason", "text"),
        col("RetireReason", "text"),
        col("Revision", "bigint"),
      ],
    },
    {
      id: "mem_FactEmbedding",
      name: "mem_FactEmbedding",
      columns: [{ name: "FactId", type: "bigint", key: "pk" }, pk("Model", "text"), col("Dimensions", "integer"), col("TextHash", "text"), col("Vector", "blob"), col("EmbeddedAt", "bigint")],
    },
    {
      id: "mem_Conflict",
      name: "mem_Conflict",
      columns: [
        pk("Id"),
        fk("CardId"),
        fk("OrgId"),
        col("FileFactId", "bigint"),
        col("HubFactId", "bigint"),
        col("FileText", "text"),
        col("HubText", "text"),
        col("Notice", "text"),
        col("DetectedAt", "bigint"),
        col("ResolvedAt", "bigint"),
        col("Revision", "bigint"),
      ],
    },
    {
      id: "mem_GeneratedFile",
      name: "mem_GeneratedFile",
      columns: [pk("Id"), fk("CardId"), fk("DirectoryId"), fk("OrgId"), col("Path", "text"), col("Content", "text"), col("ContentHash", "text"), col("GeneratedAt", "bigint"), col("Revision", "bigint")],
    },
    {
      id: "mem_IndexLine",
      name: "mem_IndexLine",
      columns: [pk("Id"), fk("DirectoryId"), fk("OrgId"), col("IndexName", "text"), col("Ordinal", "integer"), col("Raw", "text"), col("Files", "text"), col("IsRemoved", "boolean"), col("Revision", "bigint")],
    },
    {
      id: "mem_Directory",
      name: "mem_Directory",
      columns: [pk("Id"), fk("OrgId"), col("ProjectId", "bigint"), col("Path", "text"), col("RealPath", "text"), col("State", "text"), col("HasIndex", "boolean"), col("FlippedAt", "bigint"), col("Revision", "bigint")],
    },
    { id: "mem_NestedIndex", name: "mem_NestedIndex", columns: [pk("Id"), fk("DirectoryId"), fk("OrgId"), col("Name", "text"), col("RealPath", "text"), col("IsRemoved", "boolean"), col("Revision", "bigint")] },
    { id: "mem_PushTurn", name: "mem_PushTurn", columns: [pk("Id"), col("SessionKey", "text"), col("Turn", "integer"), col("FactsSent", "integer"), col("CharsSent", "integer")] },
    { id: "mem_PushedFact", name: "mem_PushedFact", columns: [pk("Id"), fk("FactId"), col("SessionKey", "text"), col("Turn", "integer"), col("PushedAt", "bigint")] },
    { id: "mem_SimilarDismissal", name: "mem_SimilarDismissal", columns: [pk("Id"), fk("OrgId"), col("FactA", "bigint"), col("FactB", "bigint"), col("At", "bigint"), col("Revision", "bigint")] },
    { id: "org_Org", name: "org_Org", columns: [pk("Id")], outside: true },
    { id: "ubt_Project", name: "ubt_Project", columns: [pk("Id")], outside: true },
  ];
  const refs: TableRefIn[] = [
    ref("r:card-org", "mem_Card", "OrgId", "org_Org"),
    ref("r:card-held", "mem_Card", "HeldFromOrgId", "org_Org", true),
    ref("r:cardfact-card", "mem_CardFact", "CardId", "mem_Card"),
    ref("r:cardfact-fact", "mem_CardFact", "FactId", "mem_Fact"),
    ref("r:vis-card", "mem_CardVisibility", "CardId", "mem_Card"),
    ref("r:vis-dir", "mem_CardVisibility", "DirectoryId", "mem_Directory"),
    ref("r:fact-org", "mem_Fact", "OrgId", "org_Org"),
    ref("r:fact-project", "mem_Fact", "ProjectId", "ubt_Project", true),
    ref("r:fact-merged", "mem_Fact", "MergedIntoId", "mem_Fact", true),
    ref("r:fact-supersedes", "mem_Fact", "SupersedesId", "mem_Fact", true),
    ref("r:emb-fact", "mem_FactEmbedding", "FactId", "mem_Fact"),
    ref("r:conflict-card", "mem_Conflict", "CardId", "mem_Card"),
    ref("r:conflict-filefact", "mem_Conflict", "FileFactId", "mem_Fact", true),
    ref("r:conflict-hubfact", "mem_Conflict", "HubFactId", "mem_Fact", true),
    ref("r:gen-card", "mem_GeneratedFile", "CardId", "mem_Card"),
    ref("r:gen-dir", "mem_GeneratedFile", "DirectoryId", "mem_Directory"),
    ref("r:line-dir", "mem_IndexLine", "DirectoryId", "mem_Directory"),
    ref("r:dir-org", "mem_Directory", "OrgId", "org_Org"),
    ref("r:dir-project", "mem_Directory", "ProjectId", "ubt_Project", true),
    ref("r:nested-dir", "mem_NestedIndex", "DirectoryId", "mem_Directory"),
    ref("r:pushed-fact", "mem_PushedFact", "FactId", "mem_Fact"),
    ref("r:dismiss-a", "mem_SimilarDismissal", "FactA", "mem_Fact", true),
    ref("r:dismiss-b", "mem_SimilarDismissal", "FactB", "mem_Fact", true),
  ];
  return { ...tableBase(), tables, refs };
}

const TYPES = ["bigint", "text", "boolean", "integer", "timestamptz", "uuid", "blob"];

/** A module of 3 to 40 tables (2 to 20 columns each, names 3 to 30 characters), 0 to 3 outside tables, about 1.5 references a table (self ones, soft ones and ones leaving from a primary key included). */
export function generateTables(seed: number, o: { tables?: number; refs?: number } = {}): TableLayoutInput {
  const rnd = mulberry32(seed);
  const int = (lo: number, hi: number) => lo + Math.floor(rnd() * (hi - lo + 1));
  const word = (n: number) => Array.from({ length: n }, () => String.fromCharCode(97 + int(0, 25))).join("");
  const drawn = int(3, 40);
  const nTables = o.tables ?? drawn;
  const nOutside = int(0, 3);
  const tables: TableIn[] = [];
  for (let k = 0; k < nTables; k++) {
    const nCols = int(2, 20);
    const columns: TableColIn[] = [pk("Id", "uuid")];
    for (let j = 1; j < nCols; j++) columns.push({ name: `${word(int(2, 26))}${j}`, type: TYPES[int(0, TYPES.length - 1)] as string });
    tables.push({ id: `t${k}`, name: `mod_${word(int(3, 26))}`, columns, ...(rnd() < 0.1 ? { planned: true, tag: "planned" } : {}) });
  }
  for (let k = 0; k < nOutside; k++) tables.push({ id: `o${k}`, name: `other_${word(int(3, 20))}`, columns: [pk("Id", "uuid")], outside: true });
  const refs: TableRefIn[] = [];
  const nRefs = o.refs ?? Math.floor(nTables * 1.5);
  for (let r = 0; r < nRefs; r++) {
    const from = tables[int(0, nTables - 1)] as TableIn;
    const targets = nOutside > 0 && rnd() < 0.2 ? tables.slice(nTables) : tables.slice(0, nTables);
    const to = targets[int(0, targets.length - 1)] as TableIn;
    const free = from.columns.filter((c) => c.key !== "pk");
    // about one in six leaves from the primary key (a key that is also a reference, as mem_FactEmbedding.FactId)
    const c = rnd() < 0.15 ? (from.columns[0] as TableColIn) : (free[int(0, free.length - 1)] as TableColIn);
    const soft = rnd() < 0.3;
    if (!soft && c.key !== "pk") c.key = "fk";
    refs.push(ref(`r${r}`, from.id, c.name, to.id, soft));
  }
  return { ...tableBase(), tables, refs };
}
