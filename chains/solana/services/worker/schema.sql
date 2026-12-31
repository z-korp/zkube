CREATE TABLE IF NOT EXISTS transactions (
  signature TEXT PRIMARY KEY,
  slot INTEGER NOT NULL,
  unreadable INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS transactions_unreadable ON transactions (unreadable) WHERE unreadable = 1;

CREATE TABLE IF NOT EXISTS results (
  day_id INTEGER NOT NULL,
  owner TEXT NOT NULL,
  owner_hex TEXT NOT NULL,
  run_id TEXT NOT NULL,
  score_key TEXT NOT NULL,
  objective_key TEXT NOT NULL,
  finalized_at INTEGER NOT NULL,
  replay_hash TEXT NOT NULL,
  signature TEXT NOT NULL,
  slot INTEGER NOT NULL,
  PRIMARY KEY (day_id, owner, run_id)
);
CREATE INDEX IF NOT EXISTS results_score ON results (day_id, score_key DESC, finalized_at, owner_hex);
CREATE INDEX IF NOT EXISTS results_objective ON results (day_id, objective_key DESC, finalized_at, owner_hex);

CREATE TABLE IF NOT EXISTS finalized_dailies (
  daily TEXT PRIMARY KEY,
  slot INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS daily_players (
  address TEXT PRIMARY KEY,
  daily TEXT NOT NULL,
  owner TEXT NOT NULL,
  entered_slot INTEGER,
  closed_slot INTEGER
);
CREATE INDEX IF NOT EXISTS daily_players_open ON daily_players (daily) WHERE closed_slot IS NULL;
CREATE TABLE IF NOT EXISTS runs (
  address TEXT PRIMARY KEY,
  owner TEXT NOT NULL,
  daily TEXT NOT NULL,
  entered_slot INTEGER,
  consumed_slot INTEGER
);
CREATE INDEX IF NOT EXISTS runs_open ON runs (daily) WHERE consumed_slot IS NULL;

CREATE TABLE IF NOT EXISTS sync (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  tip TEXT,
  gap_before TEXT,
  gap_tip TEXT,
  caught_up_at INTEGER NOT NULL DEFAULT 0
);
INSERT OR IGNORE INTO sync (id) VALUES (1);

CREATE TABLE IF NOT EXISTS keeper_lease (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  holder TEXT NOT NULL,
  expires_at INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS keeper_writes (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  pass TEXT NOT NULL,
  operation TEXT NOT NULL,
  reserved_lamports INTEGER NOT NULL,
  payer_lamports INTEGER NOT NULL,
  signature TEXT NOT NULL,
  endpoint TEXT NOT NULL,
  last_valid_block_height INTEGER NOT NULL,
  state TEXT NOT NULL CHECK (state IN ('reserved', 'confirmed', 'failed', 'expired')),
  created_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS keeper_writes_open ON keeper_writes (id) WHERE state = 'reserved';

CREATE TABLE IF NOT EXISTS keeper_scan (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  scanned_at INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS keeper_approval (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  fingerprint TEXT NOT NULL
);
