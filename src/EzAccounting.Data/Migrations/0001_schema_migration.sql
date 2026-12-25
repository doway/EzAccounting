-- 0x455A4143（ASCII 的 EZAC），用來辨識這是 EzAccounting 的資料庫
PRAGMA application_id = 1163542851;

CREATE TABLE schema_migration (
    id             BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    version        INTEGER NOT NULL UNIQUE CHECK (version > 0),
    name           TEXT    NOT NULL,
    checksum       TEXT    NOT NULL CHECK (length(checksum) = 64),
    applied_at_utc TEXT    NOT NULL
) STRICT, WITHOUT ROWID;
