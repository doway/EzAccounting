-- 營業稅申報紀錄。規則說明見 specs/004-vat-return/data-model.md。
-- 申報檔在產生時就完整保存；標示已申報後，影響申報的憑證與它們的傳票都不能再變動。

-- 官方申報檔必填的申報人資料。縣市代號的清單由程式檢查
ALTER TABLE company ADD COLUMN county TEXT CHECK (county GLOB '[A-Z]');
ALTER TABLE company ADD COLUMN filer_name TEXT NOT NULL DEFAULT '' CHECK (length(filer_name) <= 12);
ALTER TABLE company ADD COLUMN filer_phone_area TEXT NOT NULL DEFAULT ''
    CHECK (length(filer_phone_area) <= 4 AND filer_phone_area NOT GLOB '*[^0-9]*');
ALTER TABLE company ADD COLUMN filer_phone TEXT NOT NULL DEFAULT ''
    CHECK (length(filer_phone) <= 11 AND filer_phone NOT GLOB '*[^0-9]*');
ALTER TABLE company ADD COLUMN filer_phone_extension TEXT NOT NULL DEFAULT ''
    CHECK (length(filer_phone_extension) <= 5 AND filer_phone_extension NOT GLOB '*[^0-9]*');

-- period 是期別的最後一個月，一定是雙數月
CREATE TABLE vat_return (
    id                    BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    period                TEXT NOT NULL CHECK (
                              length(period) = 7 AND date(period || '-01') IS period || '-01'
                              AND CAST(substr(period, 6, 2) AS INTEGER) % 2 = 0),
    status                TEXT NOT NULL CHECK (status IN ('generated', 'filed', 'cancelled')),
    business_tax_id       TEXT NOT NULL CHECK (length(business_tax_id) = 8 AND business_tax_id NOT GLOB '*[^0-9]*'),
    media_file            BLOB NOT NULL,
    return_file           BLOB NOT NULL CHECK (length(return_file) > 0),
    generated_at_utc      TEXT NOT NULL,
    filed_on              TEXT CHECK (date(filed_on) IS filed_on AND filed_on >= date(period || '-01', '+1 month')),
    filed_at_utc          TEXT,
    settlement_voucher_id BLOB UNIQUE REFERENCES voucher (id),
    cancelled_at_utc      TEXT,
    CHECK ((status = 'generated') = (filed_on IS NULL)),
    CHECK ((filed_on IS NULL) = (filed_at_utc IS NULL)),
    CHECK (settlement_voucher_id IS NULL OR filed_on IS NOT NULL),
    CHECK ((status = 'cancelled') = (cancelled_at_utc IS NOT NULL))
) STRICT, WITHOUT ROWID;

CREATE UNIQUE INDEX vat_return_filed ON vat_return (period) WHERE status = 'filed';

-- 標示已申報時，這一期包含的憑證
CREATE TABLE vat_return_document (
    id          BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    return_id   BLOB NOT NULL REFERENCES vat_return (id),
    document_id BLOB NOT NULL REFERENCES tax_document (id),
    UNIQUE (return_id, document_id)
) STRICT, WITHOUT ROWID;

CREATE INDEX vat_return_document_by_document ON vat_return_document (document_id);

-- 申報紀錄：只能依「已產生 → 已申報 → 已取消」前進

CREATE TRIGGER vat_return_insert BEFORE INSERT ON vat_return
BEGIN
    SELECT RAISE(ABORT, 'return_locked')
    WHERE NEW.status <> 'generated' OR EXISTS (SELECT 1 FROM vat_return WHERE id = NEW.id);
    SELECT RAISE(ABORT, 'return_filed')
    WHERE EXISTS (SELECT 1 FROM vat_return WHERE period = NEW.period AND status = 'filed');
END;

CREATE TRIGGER vat_return_update BEFORE UPDATE ON vat_return
BEGIN
    SELECT RAISE(ABORT, 'return_locked')
    WHERE NEW.id IS NOT OLD.id OR NEW.period IS NOT OLD.period OR NEW.business_tax_id IS NOT OLD.business_tax_id
       OR NEW.media_file IS NOT OLD.media_file OR NEW.return_file IS NOT OLD.return_file
       OR NEW.generated_at_utc IS NOT OLD.generated_at_utc
       OR (OLD.status || NEW.status) NOT IN ('generatedfiled', 'filedcancelled')
       OR (OLD.status = 'filed' AND (
              NEW.filed_on IS NOT OLD.filed_on OR NEW.filed_at_utc IS NOT OLD.filed_at_utc
              OR NEW.settlement_voucher_id IS NOT OLD.settlement_voucher_id))
       OR (NEW.status = 'filed' AND NEW.settlement_voucher_id IS NOT NULL AND (
              EXISTS (SELECT 1 FROM vat_return WHERE settlement_voucher_id = NEW.settlement_voucher_id)
              OR NOT EXISTS (SELECT 1 FROM voucher WHERE id = NEW.settlement_voucher_id AND status = 'posted')));
    SELECT RAISE(ABORT, 'return_not_next')
    WHERE NEW.status = 'filed'
      AND NEW.period <> (SELECT strftime('%Y-%m', max(period) || '-01', '+2 months') FROM vat_return WHERE status = 'filed');
    SELECT RAISE(ABORT, 'return_outdated')
    WHERE NEW.status = 'filed'
      AND EXISTS (
          SELECT 1 FROM tax_document
          WHERE filing_period = NEW.period AND removed_at_utc IS NULL
            AND NOT EXISTS (SELECT 1 FROM vat_return_document WHERE return_id = NEW.id AND document_id = tax_document.id));
    SELECT RAISE(ABORT, 'return_not_latest')
    WHERE NEW.status = 'cancelled' AND EXISTS (SELECT 1 FROM vat_return WHERE status = 'filed' AND period > OLD.period);
END;

CREATE TRIGGER vat_return_delete BEFORE DELETE ON vat_return
BEGIN
    SELECT RAISE(ABORT, 'return_locked');
END;

CREATE TRIGGER vat_return_document_insert BEFORE INSERT ON vat_return_document
BEGIN
    SELECT RAISE(ABORT, 'return_locked')
    WHERE EXISTS (
              SELECT 1 FROM vat_return_document
              WHERE id = NEW.id OR (return_id = NEW.return_id AND document_id = NEW.document_id))
       OR NOT EXISTS (
              SELECT 1 FROM vat_return JOIN tax_document ON tax_document.filing_period = vat_return.period
              WHERE vat_return.id = NEW.return_id AND vat_return.status = 'generated'
                AND tax_document.id = NEW.document_id AND tax_document.removed_at_utc IS NULL);
END;

CREATE TRIGGER vat_return_document_update BEFORE UPDATE ON vat_return_document
BEGIN
    SELECT RAISE(ABORT, 'return_locked');
END;

CREATE TRIGGER vat_return_document_delete BEFORE DELETE ON vat_return_document
BEGIN
    SELECT RAISE(ABORT, 'return_locked');
END;

-- 已申報期別的憑證。收據可以免計入申報書，所以晚收到的收據仍可登錄

CREATE TRIGGER tax_document_insert_filed BEFORE INSERT ON tax_document
WHEN NEW.type <> 'receipt'
BEGIN
    SELECT RAISE(ABORT, 'return_filed')
    WHERE EXISTS (SELECT 1 FROM vat_return WHERE period = NEW.filing_period AND status = 'filed');
END;

CREATE TRIGGER tax_document_update_filed BEFORE UPDATE ON tax_document
WHEN EXISTS (
    SELECT 1 FROM vat_return_document JOIN vat_return ON vat_return.id = vat_return_document.return_id
    WHERE vat_return_document.document_id = OLD.id AND vat_return.status = 'filed')
BEGIN
    SELECT RAISE(ABORT, 'return_filed')
    WHERE NEW.removed_at_utc IS NOT NULL
       OR NEW.type IS NOT OLD.type OR NEW.number IS NOT OLD.number OR NEW.number_end IS NOT OLD.number_end
       OR NEW.document_month IS NOT OLD.document_month OR NEW.filing_period IS NOT OLD.filing_period
       OR NEW.counterpart_tax_id IS NOT OLD.counterpart_tax_id
       OR NEW.amount IS NOT OLD.amount OR NEW.tax IS NOT OLD.tax OR NEW.treatment IS NOT OLD.treatment
       OR NEW.customs IS NOT OLD.customs OR NEW.is_fixed_asset IS NOT OLD.is_fixed_asset
       OR NEW.non_deductible_reason IS NOT OLD.non_deductible_reason;
END;

CREATE TRIGGER tax_document_move_to_filed BEFORE UPDATE ON tax_document
WHEN NEW.type <> 'receipt' AND NEW.removed_at_utc IS NULL AND NOT EXISTS (
    SELECT 1 FROM vat_return_document JOIN vat_return ON vat_return.id = vat_return_document.return_id
    WHERE vat_return_document.document_id = OLD.id AND vat_return.status = 'filed')
BEGIN
    SELECT RAISE(ABORT, 'return_filed')
    WHERE EXISTS (SELECT 1 FROM vat_return WHERE period = NEW.filing_period AND status = 'filed');
END;

-- 沖銷會改變帳上的稅額，所以已申報憑證的傳票與有效的結轉傳票都不能沖銷
CREATE TRIGGER voucher_insert_reversal_filed BEFORE INSERT ON voucher
WHEN NEW.reverses_voucher_id IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'return_filed')
    WHERE EXISTS (
              SELECT 1 FROM vat_return WHERE settlement_voucher_id = NEW.reverses_voucher_id AND status = 'filed')
       OR EXISTS (
              SELECT 1 FROM document_voucher
              JOIN vat_return_document ON vat_return_document.document_id = document_voucher.document_id
              JOIN vat_return ON vat_return.id = vat_return_document.return_id
              WHERE document_voucher.voucher_id = NEW.reverses_voucher_id AND vat_return.status = 'filed');
END;
