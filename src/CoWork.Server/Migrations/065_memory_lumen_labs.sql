-- Lumen Labs' memory, Keep and promotion (Agents; memory, slice 4). The server's layer is memory-server (layer 'server', owner 0): every agent
-- everywhere starts with it, and only admins keep what goes in. Agents' lessons from public channels outside any project, people's "Remember for
-- Lumen Labs" and the automation "a lesson learned in two projects" suggest (MemorySuggested); an admin keeps one (MemoryKept), and it then takes
-- the place of the memories it came from. A suggestion made from a person's own memory keeps its text in memory_texts, as theirs, until it's kept.
ALTER TABLE memories ADD COLUMN takes_place_of TEXT;   -- a suggestion: JSON array of the memory ids it replaces once it's kept
