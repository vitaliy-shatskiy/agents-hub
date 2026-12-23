/** Keys of this area start with "tasksBoard."; a test enforces it. */
export const tasksBoard = {
  "tasksBoard.label": "Board",
  "tasksBoard.loading": "Reading the board...",
  "tasksBoard.failed": "The board could not be read: {reason}",
  "tasksBoard.readEmpty": "The hub sent no answer",
  "tasksBoard.same": "The task is already in that column",
  "tasksBoard.changed": "{code}: Changed meanwhile - drag again",
  "tasksBoard.left": "No longer matches the filter",
} as const;
