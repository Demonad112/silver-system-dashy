-- B02: audit.db (separate encrypted file). Append-only, HMAC hash chain.
CREATE TABLE audit_entry (
    idx        INTEGER PRIMARY KEY,          -- 0-based, gapless
    at_utc     TEXT    NOT NULL,             -- ISO-8601 round-trip UTC
    user_id    TEXT    NOT NULL,
    action     TEXT    NOT NULL,
    subject    TEXT,
    detail     TEXT,
    prev_hash  TEXT    NOT NULL,             -- hex; 64 zeros for idx 0
    hash       TEXT    NOT NULL              -- hex HMAC-SHA256
);

-- Single-row head: detects tail truncation. head_mac is an HMAC, so it cannot be forged without the audit HMAC key.
CREATE TABLE audit_head (
    id         INTEGER PRIMARY KEY CHECK (id = 1),
    entry_count INTEGER NOT NULL,
    last_hash  TEXT    NOT NULL,
    head_mac   TEXT    NOT NULL
);

CREATE TRIGGER audit_entry_no_update BEFORE UPDATE ON audit_entry
BEGIN SELECT RAISE(ABORT, 'audit_entry is append-only'); END;

CREATE TRIGGER audit_entry_no_delete BEFORE DELETE ON audit_entry
BEGIN SELECT RAISE(ABORT, 'audit_entry is append-only'); END;
