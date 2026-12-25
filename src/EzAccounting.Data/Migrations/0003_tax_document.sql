-- 進銷項憑證與附件。規則說明見 specs/003-vat-documents/data-model.md。
-- 「有效的傳票」是指還沒被沖銷的傳票，一張憑證同一時間最多一張。
-- type 與 source 的可用值由程式檢查，之後增加種類時才不必重建資料表。

CREATE TABLE tax_document (
    id                    BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    type                  TEXT    NOT NULL CHECK (type <> ''),
    number                TEXT    NOT NULL,
    number_end            TEXT    CHECK (length(number_end) = 8 AND number_end NOT GLOB '*[^0-9]*'),
    document_month        TEXT    NOT NULL CHECK (length(document_month) = 7 AND date(document_month || '-01') IS document_month || '-01'),
    issued_on             TEXT    CHECK (date(issued_on) IS issued_on AND substr(issued_on, 1, 7) = document_month),
    filing_period         TEXT    NOT NULL CHECK (length(filing_period) = 7 AND date(filing_period || '-01') IS filing_period || '-01'),
    counterpart_tax_id    TEXT    CHECK (length(counterpart_tax_id) = 8 AND counterpart_tax_id NOT GLOB '*[^0-9]*'),
    counterpart_name      TEXT    NOT NULL,
    amount                INTEGER NOT NULL CHECK (amount BETWEEN 0 AND 99999999999900 AND amount % 100 = 0),
    tax                   INTEGER NOT NULL CHECK (tax BETWEEN 0 AND 999999999900 AND tax % 100 = 0),
    treatment             TEXT    NOT NULL CHECK (treatment IN ('taxable', 'zero_rated', 'exempt', 'void', 'unused')),
    customs               TEXT    CHECK (customs IN ('1', '2')),
    is_fixed_asset        INTEGER NOT NULL CHECK (is_fixed_asset IN (0, 1)),
    non_deductible_reason TEXT    CHECK (non_deductible_reason <> ''),
    description           TEXT    NOT NULL,
    account_id            BLOB    REFERENCES account (id),
    settlement_account_id BLOB    REFERENCES account (id),
    source                TEXT    NOT NULL CHECK (source <> ''),
    created_at_utc        TEXT    NOT NULL,
    removed_at_utc        TEXT,
    CHECK ((account_id IS NULL) = (settlement_account_id IS NULL))
) STRICT, WITHOUT ROWID;

-- 發票在同一年度、同一方向內不可重複；連續發票的起訖範圍重疊由觸發器檢查。
-- 22 可能是發票或其他憑證，所以要看號碼。折讓單填的是原發票號碼，可以相同
CREATE UNIQUE INDEX tax_document_invoice ON tax_document (substr(type, 1, 1), number, substr(document_month, 1, 4))
WHERE type IN ('21', '22', '25', '31', '32', '35') AND number GLOB '[A-Z][A-Z][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'
  AND removed_at_utc IS NULL;

CREATE INDEX tax_document_by_period ON tax_document (filing_period);
CREATE INDEX tax_document_by_counterpart ON tax_document (counterpart_tax_id);
CREATE INDEX tax_document_by_account ON tax_document (account_id);
CREATE INDEX tax_document_by_settlement ON tax_document (settlement_account_id);

CREATE TABLE document_voucher (
    id             BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    document_id    BLOB NOT NULL REFERENCES tax_document (id),
    voucher_id     BLOB NOT NULL UNIQUE REFERENCES voucher (id),
    created_at_utc TEXT NOT NULL
) STRICT, WITHOUT ROWID;

CREATE INDEX document_voucher_by_document ON document_voucher (document_id);

-- 檔案存在資料資料夾的 Attachments，檔名是 sha256 加副檔名。
-- document_id 可以為空，讓之後的功能加上自己的對象
CREATE TABLE attachment (
    id             BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    document_id    BLOB    REFERENCES tax_document (id),
    file_name      TEXT    NOT NULL CHECK (file_name <> ''),
    extension      TEXT    NOT NULL CHECK (extension <> '' AND extension NOT GLOB '*[^a-z0-9]*'),
    sha256         TEXT    NOT NULL CHECK (length(sha256) = 64 AND sha256 NOT GLOB '*[^0-9a-f]*'),
    byte_size      INTEGER NOT NULL CHECK (byte_size > 0),
    added_at_utc   TEXT    NOT NULL,
    removed_at_utc TEXT
) STRICT, WITHOUT ROWID;

CREATE INDEX attachment_by_document ON attachment (document_id);

-- 憑證

CREATE TRIGGER tax_document_insert BEFORE INSERT ON tax_document
BEGIN
    SELECT RAISE(ABORT, 'document_exists')
    WHERE EXISTS (SELECT 1 FROM tax_document WHERE id = NEW.id)
       OR (NEW.type IN ('21', '22', '25', '31', '32', '35')
           AND NEW.number GLOB '[A-Z][A-Z][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'
           AND EXISTS (
              SELECT 1 FROM tax_document
              WHERE type IN ('21', '22', '25', '31', '32', '35')
                AND number GLOB '[A-Z][A-Z][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'
                AND removed_at_utc IS NULL
                AND substr(type, 1, 1) = substr(NEW.type, 1, 1)
                AND substr(document_month, 1, 4) = substr(NEW.document_month, 1, 4)
                AND substr(number, 1, 2) = substr(NEW.number, 1, 2)
                AND substr(number, 3) <= coalesce(NEW.number_end, substr(NEW.number, 3))
                AND coalesce(number_end, substr(number, 3)) >= substr(NEW.number, 3)));
    SELECT RAISE(ABORT, 'account_missing')
    WHERE (NEW.account_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM account WHERE id = NEW.account_id))
       OR (NEW.settlement_account_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM account WHERE id = NEW.settlement_account_id));
END;

CREATE TRIGGER tax_document_update BEFORE UPDATE ON tax_document
BEGIN
    SELECT RAISE(ABORT, 'document_locked')
    WHERE NEW.id IS NOT OLD.id OR NEW.source IS NOT OLD.source OR NEW.created_at_utc IS NOT OLD.created_at_utc
       OR OLD.removed_at_utc IS NOT NULL;
    SELECT RAISE(ABORT, 'document_exists')
    WHERE NEW.type IN ('21', '22', '25', '31', '32', '35') AND NEW.removed_at_utc IS NULL
      AND NEW.number GLOB '[A-Z][A-Z][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'
      AND EXISTS (
        SELECT 1 FROM tax_document
        WHERE id <> OLD.id AND type IN ('21', '22', '25', '31', '32', '35')
          AND number GLOB '[A-Z][A-Z][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'
          AND removed_at_utc IS NULL
          AND substr(type, 1, 1) = substr(NEW.type, 1, 1)
          AND substr(document_month, 1, 4) = substr(NEW.document_month, 1, 4)
          AND substr(number, 1, 2) = substr(NEW.number, 1, 2)
          AND substr(number, 3) <= coalesce(NEW.number_end, substr(NEW.number, 3))
          AND coalesce(number_end, substr(number, 3)) >= substr(NEW.number, 3));
    SELECT RAISE(ABORT, 'account_missing')
    WHERE (NEW.account_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM account WHERE id = NEW.account_id))
       OR (NEW.settlement_account_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM account WHERE id = NEW.settlement_account_id));
END;

-- 有已過帳的有效傳票時，影響分錄的欄位不可改；只要還有有效的傳票（含草稿）就不可移除
CREATE TRIGGER tax_document_update_posted BEFORE UPDATE ON tax_document
WHEN EXISTS (
    SELECT 1 FROM document_voucher
    JOIN voucher ON voucher.id = document_voucher.voucher_id
    WHERE document_voucher.document_id = OLD.id
      AND (voucher.status = 'posted' OR NEW.removed_at_utc IS NOT NULL)
      AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = voucher.id))
BEGIN
    SELECT RAISE(ABORT, 'document_posted')
    WHERE NEW.removed_at_utc IS NOT NULL
       OR NEW.type IS NOT OLD.type OR NEW.number IS NOT OLD.number OR NEW.number_end IS NOT OLD.number_end
       OR NEW.document_month IS NOT OLD.document_month OR NEW.issued_on IS NOT OLD.issued_on
       OR NEW.counterpart_tax_id IS NOT OLD.counterpart_tax_id
       OR NEW.amount IS NOT OLD.amount OR NEW.tax IS NOT OLD.tax OR NEW.treatment IS NOT OLD.treatment
       OR NEW.customs IS NOT OLD.customs OR NEW.is_fixed_asset IS NOT OLD.is_fixed_asset
       OR NEW.non_deductible_reason IS NOT OLD.non_deductible_reason
       OR NEW.account_id IS NOT OLD.account_id OR NEW.settlement_account_id IS NOT OLD.settlement_account_id;
END;

CREATE TRIGGER tax_document_delete BEFORE DELETE ON tax_document
BEGIN
    SELECT RAISE(ABORT, 'document_locked');
END;

CREATE TRIGGER account_delete_document BEFORE DELETE ON account
WHEN EXISTS (SELECT 1 FROM tax_document WHERE account_id = OLD.id OR settlement_account_id = OLD.id)
BEGIN
    SELECT RAISE(ABORT, 'account_in_use');
END;

-- 憑證與傳票的連結：草稿可以換掉，過帳後永久保留

CREATE TRIGGER document_voucher_insert BEFORE INSERT ON document_voucher
BEGIN
    SELECT RAISE(ABORT, 'document_locked')
    WHERE EXISTS (SELECT 1 FROM document_voucher WHERE id = NEW.id OR voucher_id = NEW.voucher_id)
       OR NOT EXISTS (SELECT 1 FROM tax_document WHERE id = NEW.document_id AND removed_at_utc IS NULL)
       OR NOT EXISTS (SELECT 1 FROM voucher WHERE id = NEW.voucher_id AND status = 'draft' AND reverses_voucher_id IS NULL);
    SELECT RAISE(ABORT, 'document_posted')
    WHERE EXISTS (
        SELECT 1 FROM document_voucher WHERE document_id = NEW.document_id
        AND NOT EXISTS (
            SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = document_voucher.voucher_id));
END;

CREATE TRIGGER document_voucher_update BEFORE UPDATE ON document_voucher
BEGIN
    SELECT RAISE(ABORT, 'document_locked');
END;

CREATE TRIGGER document_voucher_delete BEFORE DELETE ON document_voucher
BEGIN
    SELECT RAISE(ABORT, 'voucher_posted')
    WHERE EXISTS (SELECT 1 FROM voucher WHERE id = OLD.voucher_id AND status = 'posted');
END;

CREATE TRIGGER voucher_delete_document BEFORE DELETE ON voucher
WHEN EXISTS (SELECT 1 FROM document_voucher WHERE voucher_id = OLD.id)
BEGIN
    SELECT RAISE(ABORT, 'voucher_from_document');
END;

-- 附件：不可刪除或改內容，只能標示移除

CREATE TRIGGER attachment_insert BEFORE INSERT ON attachment
BEGIN
    SELECT RAISE(ABORT, 'attachment_locked') WHERE EXISTS (SELECT 1 FROM attachment WHERE id = NEW.id);
END;

CREATE TRIGGER attachment_update BEFORE UPDATE ON attachment
BEGIN
    SELECT RAISE(ABORT, 'attachment_locked')
    WHERE OLD.removed_at_utc IS NOT NULL OR NEW.id IS NOT OLD.id OR NEW.document_id IS NOT OLD.document_id
       OR NEW.file_name IS NOT OLD.file_name OR NEW.extension IS NOT OLD.extension
       OR NEW.sha256 IS NOT OLD.sha256 OR NEW.byte_size IS NOT OLD.byte_size OR NEW.added_at_utc IS NOT OLD.added_at_utc;
END;

CREATE TRIGGER attachment_delete BEFORE DELETE ON attachment
BEGIN
    SELECT RAISE(ABORT, 'attachment_locked');
END;
