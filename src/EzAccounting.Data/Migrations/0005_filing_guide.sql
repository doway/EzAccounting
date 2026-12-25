-- 使用者標示完成的申報步驟，以及屬於某一期營業稅的附件。規則說明見 specs/005-filing-guide/data-model.md。

-- 這是使用者的備忘，不是帳務資料，所以可以刪除。種類由程式檢查，日後新增工作不必重建資料表
CREATE TABLE task_step (
    id               BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    task             TEXT NOT NULL CHECK (task <> ''),
    period           TEXT NOT NULL CHECK (period <> ''),
    step             TEXT NOT NULL CHECK (step <> ''),
    completed_at_utc TEXT NOT NULL,
    UNIQUE (task, period, step)
) STRICT, WITHOUT ROWID;

-- 收執聯與繳款證明屬於期別，不屬於申報紀錄：取消後重新申報時仍要保留
ALTER TABLE attachment ADD COLUMN filing_period TEXT CHECK (
    length(filing_period) = 7 AND date(filing_period || '-01') IS filing_period || '-01'
    AND CAST(substr(filing_period, 6, 2) AS INTEGER) % 2 = 0);

CREATE INDEX attachment_by_filing_period ON attachment (filing_period);

DROP TRIGGER attachment_insert;

CREATE TRIGGER attachment_insert BEFORE INSERT ON attachment
BEGIN
    SELECT RAISE(ABORT, 'attachment_locked')
    WHERE EXISTS (SELECT 1 FROM attachment WHERE id = NEW.id)
       OR (NEW.document_id IS NULL) = (NEW.filing_period IS NULL);
END;

DROP TRIGGER attachment_update;

CREATE TRIGGER attachment_update BEFORE UPDATE ON attachment
BEGIN
    SELECT RAISE(ABORT, 'attachment_locked')
    WHERE OLD.removed_at_utc IS NOT NULL OR NEW.id IS NOT OLD.id OR NEW.document_id IS NOT OLD.document_id
       OR NEW.filing_period IS NOT OLD.filing_period
       OR NEW.file_name IS NOT OLD.file_name OR NEW.extension IS NOT OLD.extension
       OR NEW.sha256 IS NOT OLD.sha256 OR NEW.byte_size IS NOT OLD.byte_size OR NEW.added_at_utc IS NOT OLD.added_at_utc;
END;
