// Planted fixture for tsv_lint --self-test — mirrors the real PipelineSteps.Table
// shape closely enough for pipeline_step_table()'s parser. Never compiled.
//
// GoodStep/NeedsGhost/TabCountBug exist in bad-graph.tsv (no drift finding).
// OnlyInCsTable is deliberately absent from bad-graph.tsv  -> Table→graph fires.
// ShadowChain is a CHAIN row in bad-graph.tsv              -> shadow rule fires.
// NotInCsTable is deliberately absent here                 -> graph→Table fires.
static readonly Dictionary<string, Action> Table = new Dictionary<string, Action>
{
    { "GoodStep", null },
    { "NeedsGhost", null },
    { "TabCountBug", null },
    { "OnlyInCsTable", null },
    { "ShadowChain", null },
};
static readonly HashSet<string> ValidationExclusions = new HashSet<string>();
