-- Status (ideas/everyday-conversation, slice 12): what a person says about themselves ("🌴 On leave until Mon 22 Dec"), and when it clears.
ALTER TABLE people ADD COLUMN status_emoji TEXT;
ALTER TABLE people ADD COLUMN status_text TEXT;
ALTER TABLE people ADD COLUMN status_until INTEGER;
