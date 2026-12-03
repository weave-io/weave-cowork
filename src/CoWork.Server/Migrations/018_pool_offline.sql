-- A pool that has been gone longer than the grace period (30 s) is offline: since when, from the PoolWentOffline event; cleared when it
-- connects again (brief 1.1, mockups/cowork/pool-offline.html). Its sandboxes' states say the rest: offline, or lost once it's removed.
ALTER TABLE pools ADD COLUMN offline_since INTEGER;
