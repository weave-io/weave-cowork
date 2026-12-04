-- Server secrets are encrypted with the key ring under the data folder (ServerSecrets.cs). A value an older build kept in plain text is
-- protected=0 until the server's next start encrypts it, before anything reads it.
ALTER TABLE server_secrets ADD COLUMN protected INTEGER NOT NULL DEFAULT 0;
