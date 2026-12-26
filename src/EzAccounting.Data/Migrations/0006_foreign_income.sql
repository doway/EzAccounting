-- 外幣憑證與 PayPal 交易。規則說明見 specs/008-foreign-income/data-model.md。
-- 「有效的入帳紀錄」是指傳票還沒被沖銷的紀錄。
-- kind 的可用值由程式檢查，之後增加種類時才不必重建資料表。

ALTER TABLE tax_document ADD COLUMN currency TEXT CHECK (length(currency) = 3);
ALTER TABLE tax_document ADD COLUMN foreign_amount INTEGER CHECK (foreign_amount > 0);
ALTER TABLE tax_document ADD COLUMN exchange_rate_e8 INTEGER CHECK (exchange_rate_e8 > 0);
ALTER TABLE tax_document ADD COLUMN exchange_rate_source TEXT CHECK (
    (currency IS NULL) = (foreign_amount IS NULL) AND (currency IS NULL) = (exchange_rate_e8 IS NULL)
    AND (currency IS NULL) = (exchange_rate_source IS NULL) AND exchange_rate_source <> '');

CREATE TRIGGER tax_document_update_foreign BEFORE UPDATE ON tax_document
WHEN (NEW.currency IS NOT OLD.currency OR NEW.foreign_amount IS NOT OLD.foreign_amount
      OR NEW.exchange_rate_e8 IS NOT OLD.exchange_rate_e8 OR NEW.exchange_rate_source IS NOT OLD.exchange_rate_source)
 AND EXISTS (
    SELECT 1 FROM document_voucher
    JOIN voucher ON voucher.id = document_voucher.voucher_id
    WHERE document_voucher.document_id = OLD.id AND voucher.status = 'posted'
      AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = voucher.id))
BEGIN
    SELECT RAISE(ABORT, 'document_posted');
END;

-- 金額是該幣別的最小單位，支出為負。淨額是 gross + fee
CREATE TABLE paypal_transaction (
    id               BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    transaction_code TEXT    NOT NULL CHECK (transaction_code <> ''),
    reference_code   TEXT    NOT NULL,
    currency         TEXT    NOT NULL CHECK (length(currency) = 3),
    gross            INTEGER NOT NULL CHECK (gross <> 0),
    fee              INTEGER NOT NULL,
    balance          INTEGER,
    occurred_at_utc  TEXT    NOT NULL,
    occurred_on      TEXT    NOT NULL CHECK (date(occurred_on) IS occurred_on),
    type_name        TEXT    NOT NULL,
    event_code       TEXT    NOT NULL,
    counterpart_name TEXT    NOT NULL,
    invoice_number   TEXT    NOT NULL,
    kind             TEXT    NOT NULL CHECK (kind <> ''),
    created_at_utc   TEXT    NOT NULL
) STRICT, WITHOUT ROWID;

-- 換匯的兩列可能使用相同的編號，所以要加上幣別與方向
CREATE UNIQUE INDEX paypal_transaction_key ON paypal_transaction (transaction_code, currency, gross > 0);

CREATE TABLE paypal_posting (
    id             BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    transaction_id BLOB NOT NULL REFERENCES paypal_transaction (id),
    voucher_id     BLOB NOT NULL REFERENCES voucher (id),
    document_id    BLOB REFERENCES tax_document (id),
    created_at_utc TEXT NOT NULL,
    UNIQUE (voucher_id, transaction_id)
) STRICT, WITHOUT ROWID;

CREATE INDEX paypal_posting_by_transaction ON paypal_posting (transaction_id);
CREATE INDEX paypal_posting_by_document ON paypal_posting (document_id);

-- 交易：匯入後只能改分類；從來沒有入帳過的才能刪除

CREATE TRIGGER paypal_transaction_insert BEFORE INSERT ON paypal_transaction
BEGIN
    SELECT RAISE(ABORT, 'paypal_transaction_exists')
    WHERE EXISTS (
        SELECT 1 FROM paypal_transaction
        WHERE id = NEW.id
           OR (transaction_code = NEW.transaction_code AND currency = NEW.currency AND (gross > 0) = (NEW.gross > 0)));
END;

CREATE TRIGGER paypal_transaction_update BEFORE UPDATE ON paypal_transaction
BEGIN
    SELECT RAISE(ABORT, 'paypal_transaction_locked')
    WHERE NEW.id IS NOT OLD.id OR NEW.transaction_code IS NOT OLD.transaction_code OR NEW.reference_code IS NOT OLD.reference_code
       OR NEW.currency IS NOT OLD.currency OR NEW.gross IS NOT OLD.gross OR NEW.fee IS NOT OLD.fee OR NEW.balance IS NOT OLD.balance
       OR NEW.occurred_at_utc IS NOT OLD.occurred_at_utc OR NEW.occurred_on IS NOT OLD.occurred_on
       OR NEW.type_name IS NOT OLD.type_name OR NEW.event_code IS NOT OLD.event_code
       OR NEW.counterpart_name IS NOT OLD.counterpart_name OR NEW.invoice_number IS NOT OLD.invoice_number
       OR NEW.created_at_utc IS NOT OLD.created_at_utc;
    SELECT RAISE(ABORT, 'paypal_posted')
    WHERE EXISTS (
        SELECT 1 FROM paypal_posting WHERE transaction_id = OLD.id
        AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = paypal_posting.voucher_id));
END;

CREATE TRIGGER paypal_transaction_delete BEFORE DELETE ON paypal_transaction
BEGIN
    SELECT RAISE(ABORT, 'paypal_transaction_locked')
    WHERE EXISTS (SELECT 1 FROM paypal_posting WHERE transaction_id = OLD.id);
END;

-- 入帳紀錄：和傳票在同一個交易內建立並過帳，之後永久保留

CREATE TRIGGER paypal_posting_insert BEFORE INSERT ON paypal_posting
BEGIN
    SELECT RAISE(ABORT, 'paypal_transaction_locked')
    WHERE EXISTS (
              SELECT 1 FROM paypal_posting
              WHERE id = NEW.id OR (voucher_id = NEW.voucher_id AND transaction_id = NEW.transaction_id))
       OR NOT EXISTS (SELECT 1 FROM voucher WHERE id = NEW.voucher_id AND status = 'draft' AND reverses_voucher_id IS NULL);
    SELECT RAISE(ABORT, 'paypal_posted')
    WHERE EXISTS (SELECT 1 FROM paypal_transaction WHERE id = NEW.transaction_id AND kind = 'hold')
       OR EXISTS (
              SELECT 1 FROM paypal_posting WHERE transaction_id = NEW.transaction_id
              AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = paypal_posting.voucher_id));
    SELECT RAISE(ABORT, 'document_paid')
    WHERE EXISTS (
        SELECT 1 FROM paypal_posting WHERE document_id = NEW.document_id
        AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = paypal_posting.voucher_id));
END;

CREATE TRIGGER paypal_posting_update BEFORE UPDATE ON paypal_posting
BEGIN
    SELECT RAISE(ABORT, 'paypal_transaction_locked');
END;

CREATE TRIGGER paypal_posting_delete BEFORE DELETE ON paypal_posting
BEGIN
    SELECT RAISE(ABORT, 'paypal_transaction_locked');
END;

-- PayPal 科目的原幣餘額與平均成本只能由入帳紀錄、沖銷與年底評價改變
CREATE TRIGGER voucher_post_paypal BEFORE UPDATE ON voucher
WHEN OLD.status = 'draft' AND NEW.status = 'posted' AND NEW.reverses_voucher_id IS NULL AND NEW.kind <> 'exchange_revaluation'
BEGIN
    SELECT RAISE(ABORT, 'paypal_account_locked')
    WHERE EXISTS (
              SELECT 1 FROM voucher_line JOIN account ON account.id = account_id
              WHERE voucher_id = NEW.id AND role GLOB 'paypal_*')
      AND NOT EXISTS (SELECT 1 FROM paypal_posting WHERE voucher_id = NEW.id);
END;

-- 沖銷較早的入帳會讓之後的平均成本不正確；沖銷已收款的憑證會讓應收帳款不正確
CREATE TRIGGER voucher_insert_reversal_paypal BEFORE INSERT ON voucher
WHEN NEW.reverses_voucher_id IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'paypal_not_latest')
    WHERE EXISTS (
        SELECT 1 FROM paypal_posting AS target
        JOIN voucher AS target_voucher ON target_voucher.id = target.voucher_id
        JOIN paypal_transaction AS target_transaction ON target_transaction.id = target.transaction_id
        JOIN paypal_transaction AS other_transaction ON other_transaction.currency = target_transaction.currency
        JOIN paypal_posting AS other ON other.transaction_id = other_transaction.id
        JOIN voucher AS other_voucher ON other_voucher.id = other.voucher_id
        WHERE target.voucher_id = NEW.reverses_voucher_id
          AND (other_voucher.number_year, other_voucher.number_seq) > (target_voucher.number_year, target_voucher.number_seq)
          AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = other_voucher.id));
    SELECT RAISE(ABORT, 'document_paid')
    WHERE EXISTS (
        SELECT 1 FROM document_voucher
        JOIN paypal_posting ON paypal_posting.document_id = document_voucher.document_id
        WHERE document_voucher.voucher_id = NEW.reverses_voucher_id
          AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = paypal_posting.voucher_id));
END;
