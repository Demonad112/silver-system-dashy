-- B07 calls collector + quick-log. No raw phone number is stored anywhere (D9): number_hash is an
-- HMAC-SHA256 pseudonym under a per-install key, last4 is the display hint.
CREATE TABLE calls (
    event_id     TEXT PRIMARY KEY,
    client_id    TEXT,
    number_hash  TEXT,
    last4        TEXT CHECK (last4 IS NULL OR (length(last4) BETWEEN 1 AND 4 AND last4 NOT GLOB '*[^0-9]*')),
    direction    TEXT NOT NULL CHECK (direction IN ('other', 'incoming', 'outgoing', 'missed', 'voicemail', 'rejected', 'blocked')),
    started_at   INTEGER NOT NULL,
    duration_s   INTEGER NOT NULL CHECK (duration_s >= 0),
    origin       TEXT NOT NULL CHECK (origin IN ('xml', 'manual')),
    ingested_at  INTEGER NOT NULL
);

CREATE INDEX ix_calls_time ON calls (started_at);
CREATE INDEX ix_calls_number_time ON calls (number_hash, started_at);

-- Draft time entries (D8: drafts only; nothing is sent to ConnectWise in V1). The summary is owner text,
-- stored as AES-256-GCM ciphertext under its own HKDF sub-key and bound to the draft id and client.
CREATE TABLE time_drafts (
    id           TEXT PRIMARY KEY,
    event_id     TEXT NOT NULL,
    client_id    TEXT,
    number_hash  TEXT,
    started_at   INTEGER NOT NULL,
    minutes      INTEGER NOT NULL CHECK (minutes BETWEEN 1 AND 1440),
    summary_ct   BLOB NOT NULL,
    status       TEXT NOT NULL DEFAULT 'draft' CHECK (status = 'draft'),
    created_at   INTEGER NOT NULL
);

CREATE INDEX ix_time_drafts_time ON time_drafts (started_at);
