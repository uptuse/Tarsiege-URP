// Planted fixture: the parser anchor exists but the Table has ZERO entries.
// pipeline_step_table() must return an empty set and the lint must report the
// cross-check as vacuous rather than silently skipping it.
static readonly Dictionary<string, Action> Table = new Dictionary<string, Action>
{
};
static readonly HashSet<string> ValidationExclusions = new HashSet<string>();
