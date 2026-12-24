/** Keys of this area start with "graphAsof."; a test enforces it. */
export const graphAsof = {
  "graphAsof.now": "As of: now",
  "graphAsof.at": "As of: {at}",
  "graphAsof.menu": "View the graph as of",
  "graphAsof.custom": "Date and time...",
  "graphAsof.hourAgo": "1 h ago",
  "graphAsof.yesterday": "Yesterday",
  "graphAsof.weekAgo": "A week ago",
  "graphAsof.nowItem": "Now",
  "graphAsof.previous": "Previous change",
  "graphAsof.next": "Next change",
  "graphAsof.future": "Pick a moment that has already passed.",
  "graphAsof.dialog": "View the graph as of a date and time",
  "graphAsof.field": "Date and time",
  "graphAsof.hint": "DD.MM.YYYY HH:mm",
  "graphAsof.show": "Show",
  "graphAsof.banner": "Viewing the graph as of {at} (read-only)",
  "graphAsof.bannerCounts": "Viewing the graph as of {at} (read-only) · {counts}",
  "graphAsof.counts":
    "{addedNodes, plural, one {# node} other {# nodes}} and {addedEdges, plural, one {# edge} other {# edges}} added since, {removedNodes, plural, one {# node} other {# nodes}} and {removedEdges, plural, one {# edge} other {# edges}} removed",
  "graphAsof.countsAtLeast":
    "at least {addedNodes, plural, one {# node} other {# nodes}} and {addedEdges, plural, one {# edge} other {# edges}} added since, {removedNodes, plural, one {# node} other {# nodes}} and {removedEdges, plural, one {# edge} other {# edges}} removed (a walk was cut to its cap)",
  "graphAsof.back": "Back to now",
} as const;
