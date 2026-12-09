-- B01 core store. Events carry pointers and metadata only; there is no body or attachment column.
CREATE TABLE clients (
    id           TEXT PRIMARY KEY,
    name         TEXT NOT NULL,
    tier         TEXT NOT NULL CHECK (tier IN ('Standard', 'Strict', 'MailOnly')),
    mode         TEXT NOT NULL CHECK (mode IN ('Api', 'MailOnly')),
    vip          INTEGER NOT NULL DEFAULT 0,
    updated_at   INTEGER NOT NULL
);

CREATE TABLE events (
    id              TEXT PRIMARY KEY,
    occurred_at     INTEGER NOT NULL,
    source          TEXT NOT NULL,
    kind            TEXT NOT NULL,
    client_id       TEXT,
    device_key      TEXT,
    subject_ct      BLOB NOT NULL,
    pointer_scheme  TEXT NOT NULL,
    pointer_id      TEXT NOT NULL,
    sender_hash     TEXT,
    urgency_hint    INTEGER NOT NULL DEFAULT 0,
    ingested_at     INTEGER NOT NULL
);

CREATE INDEX ix_events_client_time ON events (client_id, occurred_at);
CREATE INDEX ix_events_rank ON events (occurred_at, client_id, kind, urgency_hint);
CREATE INDEX ix_events_pointer ON events (source, pointer_scheme, pointer_id);

-- Hourly per-client rollup, maintained by EventRepository; keeps ranked-input queries O(buckets) not O(events).
CREATE TABLE event_rollup (
    client_id    TEXT NOT NULL,
    bucket       INTEGER NOT NULL,
    event_count  INTEGER NOT NULL,
    alert_count  INTEGER NOT NULL,
    max_urgency  INTEGER NOT NULL,
    latest_at    INTEGER NOT NULL,
    PRIMARY KEY (client_id, bucket)
) WITHOUT ROWID;

CREATE TABLE state (
    key         TEXT PRIMARY KEY,
    value       TEXT NOT NULL,
    updated_at  INTEGER NOT NULL
);
