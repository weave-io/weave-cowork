-- Documents in a tool (writing together, slice 3: an issue's description; decision 8: a page, read only here): its title, address and the
-- fields that stay the tool's (state, assignee, team), and whether it's read only here. A source's kind is repository, issue or page; for an
-- issue or a page, ref is its kind in the service and path its id (LUM-142).
ALTER TABLE document_sources ADD COLUMN title TEXT;
ALTER TABLE document_sources ADD COLUMN url TEXT;
ALTER TABLE document_sources ADD COLUMN fields TEXT;
ALTER TABLE document_sources ADD COLUMN read_only INTEGER NOT NULL DEFAULT 0;
