-- The tool gateway (access on demand, slice 4): access to a tool's resource (a Linear team) is kept by its id, with the name and key people
-- read (Checkout, LUM), from AccessRequested's name and key.
ALTER TABLE task_access ADD COLUMN resource_name TEXT;
ALTER TABLE task_access ADD COLUMN resource_key TEXT;
