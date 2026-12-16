import Database from "better-sqlite3";
import fs from "node:fs";
import path from "node:path";

const filename = process.env.DATABASE_PATH || "./data/cloudinstall.db";
fs.mkdirSync(path.dirname(path.resolve(filename)), { recursive: true });
export const db = new Database(filename);
db.pragma("journal_mode = WAL");
db.pragma("foreign_keys = ON");
db.exec(`
CREATE TABLE IF NOT EXISTS users (
 id TEXT PRIMARY KEY, email TEXT NOT NULL UNIQUE, password_hash TEXT NOT NULL, created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS packages (
 id TEXT PRIMARY KEY, user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
 name TEXT NOT NULL, total_bytes INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS package_files (
 id TEXT PRIMARY KEY, package_id TEXT NOT NULL REFERENCES packages(id) ON DELETE CASCADE,
 relative_path TEXT NOT NULL, object_key TEXT NOT NULL UNIQUE, size_bytes INTEGER NOT NULL DEFAULT 0,
 content_type TEXT, etag TEXT, created_at TEXT NOT NULL,
 UNIQUE(package_id, relative_path)
);
CREATE INDEX IF NOT EXISTS idx_packages_user ON packages(user_id);
CREATE INDEX IF NOT EXISTS idx_files_package ON package_files(package_id);
`);
