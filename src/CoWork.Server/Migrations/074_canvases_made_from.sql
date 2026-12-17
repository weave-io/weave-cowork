-- Turn into a Diagram or a Plan (whiteboard slice 4): a canvas an agent opened from parts of a whiteboard in the same thread (CanvasOpened's
-- `from`) says where it came from, and the whiteboard says what those parts turned into. No canvas opened before this had a `from`.
CREATE TABLE canvases_made_from (
  canvas_id INTEGER PRIMARY KEY,               -- the canvas opened from the board (a Diagram, a Plan, …)
  board_id INTEGER NOT NULL,                   -- the whiteboard it came from
  parts TEXT NOT NULL,                         -- JSON: the ids of the parts it was made from, like ["s1"]
  section TEXT                                 -- the section they are, or are in, when there is one: what it's "from"
);
CREATE INDEX canvases_made_from_board ON canvases_made_from(board_id);
