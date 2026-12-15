-- Automations' drafts (ideas/automations, slice 3, decided 15 December 2026): an agent may draft an automation (cowork_draft_automation,
-- AutomationDrafted in automation-{id}); it stays a draft, doing nothing, until a lead of the project turns it on.
ALTER TABLE automations ADD COLUMN drafted_by INTEGER;          -- the agent that drafted it, if one did
ALTER TABLE automations ADD COLUMN drafted_in INTEGER;          -- the thread it was drafted in
