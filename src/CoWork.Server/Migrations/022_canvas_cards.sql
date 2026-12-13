-- A canvas's card in its thread (pluggable canvas, slice 2): Conversation's thread view builds a post of kind `canvas` from CanvasOpened, with
-- the post id Open canvas gave it, and keeps its version in step; Canvas state remembers which post is the canvas's card.
ALTER TABLE canvases ADD COLUMN post_id INTEGER;
