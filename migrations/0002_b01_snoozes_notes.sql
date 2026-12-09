-- B06d: persisted snoozes and client notes. Free text (snooze reason, note text) is stored as
-- AES-256-GCM ciphertext under its own HKDF sub-key, on top of SQLCipher (same as event subjects).
CREATE TABLE snoozes (
    client_id    TEXT PRIMARY KEY,
    until_at     INTEGER NOT NULL,
    reason_ct    BLOB NOT NULL,
    created_at   INTEGER NOT NULL
);

CREATE TABLE notes (
    id           TEXT PRIMARY KEY,
    client_id    TEXT NOT NULL,
    at           INTEGER NOT NULL,
    text_ct      BLOB NOT NULL
);

CREATE INDEX ix_notes_client_time ON notes (client_id, at);
