-- The OCI runtime a pool's sandboxes run on, as it said when it last connected (PoolConnected's runtime; access on demand, decision 9):
-- runsc (gVisor, the podman pool's default), crun, or another its admin chose. NULL: a pool from before that says nothing about it.
ALTER TABLE pools ADD COLUMN runtime TEXT;
