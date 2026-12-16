-- Library: Card sources knows which document version or artifact version a filed card came from (slices 4 to 6), so an artifact redacted takes
-- its card with it as a redacted post does. Card sources is read from the log again once (Program.cs).
ALTER TABLE library_cards ADD COLUMN source_ref INTEGER;       -- thread: its root post; document: its canvas; artifact: the artifact
ALTER TABLE library_cards ADD COLUMN source_version INTEGER;   -- a document's named version, an artifact's version
-- The filing queue's state may also be 'gone': a withdrawn card's source that itself went away (CardWithdrawn.sourceGone), never filed again.
