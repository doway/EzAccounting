-- 會計核心。規則說明見 specs/002-accounting-core/data-model.md。
-- 觸發器以 RAISE(ABORT, 代碼) 拒絕，代碼由 LedgerDatabase 轉成中文說明。
-- INSERT OR REPLACE 會先刪除衝突的舊資料，而且不會觸發 DELETE 觸發器，
-- 因此每張表都在 BEFORE INSERT 檢查主鍵與唯一值是否已存在。

CREATE TABLE company (
    id                      BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    singleton               INTEGER NOT NULL UNIQUE CHECK (singleton = 1),
    name                    TEXT    NOT NULL CHECK (trim(name) <> ''),
    business_tax_id         TEXT    CHECK (length(business_tax_id) = 8 AND business_tax_id NOT GLOB '*[^0-9]*'),
    tax_registration_number TEXT    CHECK (length(tax_registration_number) = 9 AND tax_registration_number NOT GLOB '*[^0-9]*'),
    representative          TEXT    NOT NULL,
    address                 TEXT    NOT NULL,
    established_on          TEXT    CHECK (date(established_on) IS established_on),
    opened_on               TEXT    NOT NULL CHECK (date(opened_on) IS opened_on),
    created_at_utc          TEXT    NOT NULL
) STRICT, WITHOUT ROWID;

CREATE TRIGGER company_insert BEFORE INSERT ON company
BEGIN
    SELECT RAISE(ABORT, 'company_exists') WHERE EXISTS (SELECT 1 FROM company);
END;

CREATE TRIGGER company_update BEFORE UPDATE ON company
BEGIN
    SELECT RAISE(ABORT, 'company_locked')
    WHERE NEW.id IS NOT OLD.id OR NEW.opened_on IS NOT OLD.opened_on;
END;

CREATE TRIGGER company_delete BEFORE DELETE ON company
BEGIN
    SELECT RAISE(ABORT, 'company_locked');
END;

CREATE TABLE account (
    id        BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    code      TEXT    NOT NULL UNIQUE CHECK (code <> '' AND code NOT GLOB '*[^0-9]*'),
    name      TEXT    NOT NULL CHECK (trim(name) <> ''),
    type      TEXT    NOT NULL CHECK (type IN (
                  'asset', 'liability', 'equity', 'revenue', 'cost', 'expense',
                  'non_operating_income', 'non_operating_expense', 'income_tax')),
    role      TEXT    UNIQUE,
    is_active INTEGER NOT NULL CHECK (is_active IN (0, 1))
) STRICT, WITHOUT ROWID;

CREATE TABLE accounting_period (
    id            BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    period        TEXT NOT NULL UNIQUE CHECK (length(period) = 7 AND date(period || '-01') IS period || '-01'),
    status        TEXT NOT NULL CHECK (status IN ('open', 'closed')),
    closed_at_utc TEXT,
    CHECK ((status = 'closed') = (closed_at_utc IS NOT NULL))
) STRICT, WITHOUT ROWID;

CREATE TABLE voucher (
    id                  BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    kind                TEXT    NOT NULL CHECK (kind <> ''),
    voucher_date        TEXT    NOT NULL CHECK (date(voucher_date) IS voucher_date),
    description         TEXT    NOT NULL,
    status              TEXT    NOT NULL CHECK (status IN ('draft', 'posted')),
    number_year         INTEGER,
    number_seq          INTEGER CHECK (number_seq > 0),
    reverses_voucher_id BLOB    UNIQUE REFERENCES voucher (id),
    created_at_utc      TEXT    NOT NULL,
    posted_at_utc       TEXT,
    UNIQUE (number_year, number_seq),
    CHECK (reverses_voucher_id IS NOT id),
    CHECK ((status = 'posted') = (number_year IS NOT NULL)),
    CHECK ((status = 'posted') = (number_seq IS NOT NULL)),
    CHECK ((status = 'posted') = (posted_at_utc IS NOT NULL))
) STRICT, WITHOUT ROWID;

CREATE INDEX voucher_by_date ON voucher (voucher_date);

CREATE TABLE voucher_line (
    id               BLOB    NOT NULL PRIMARY KEY CHECK (length(id) = 16),
    voucher_id       BLOB    NOT NULL REFERENCES voucher (id),
    line_no          INTEGER NOT NULL CHECK (line_no > 0),
    account_id       BLOB    NOT NULL REFERENCES account (id),
    debit            INTEGER NOT NULL CHECK (debit BETWEEN 0 AND 999999999999999),
    credit           INTEGER NOT NULL CHECK (credit BETWEEN 0 AND 999999999999999),
    memo             TEXT    NOT NULL,
    currency         TEXT    CHECK (length(currency) = 3),
    foreign_amount   INTEGER CHECK (foreign_amount >= 0),
    exchange_rate_e8 INTEGER CHECK (exchange_rate_e8 > 0),
    UNIQUE (voucher_id, line_no),
    CHECK ((debit = 0) <> (credit = 0)),
    CHECK ((currency IS NULL) = (foreign_amount IS NULL)),
    CHECK ((currency IS NULL) = (exchange_rate_e8 IS NULL))
) STRICT, WITHOUT ROWID;

CREATE INDEX voucher_line_by_account ON voucher_line (account_id);

-- 科目：使用過或程式需要的不可刪除，使用過的不可改編號與類別

CREATE TRIGGER account_insert BEFORE INSERT ON account
BEGIN
    SELECT RAISE(ABORT, 'account_exists')
    WHERE EXISTS (SELECT 1 FROM account WHERE id = NEW.id OR code = NEW.code OR role = NEW.role);
END;

CREATE TRIGGER account_update BEFORE UPDATE ON account
BEGIN
    SELECT RAISE(ABORT, 'account_locked')
    WHERE NEW.id IS NOT OLD.id OR (OLD.role IS NOT NULL AND NEW.role IS NOT OLD.role);
    SELECT RAISE(ABORT, 'account_exists')
    WHERE EXISTS (SELECT 1 FROM account WHERE id <> OLD.id AND (code = NEW.code OR role = NEW.role));
    SELECT RAISE(ABORT, 'account_in_use')
    WHERE (NEW.code <> OLD.code OR NEW.type <> OLD.type)
      AND EXISTS (SELECT 1 FROM voucher_line WHERE account_id = OLD.id);
END;

CREATE TRIGGER account_delete BEFORE DELETE ON account
BEGIN
    SELECT RAISE(ABORT, 'account_locked') WHERE OLD.role IS NOT NULL;
    SELECT RAISE(ABORT, 'account_in_use')
    WHERE EXISTS (SELECT 1 FROM voucher_line WHERE account_id = OLD.id);
END;

-- 會計期間：從帳務開始日的月份起連續，只能依序關帳，不可重新開放

CREATE TRIGGER accounting_period_insert BEFORE INSERT ON accounting_period
BEGIN
    SELECT RAISE(ABORT, 'period_locked')
    WHERE NEW.status <> 'open' OR EXISTS (SELECT 1 FROM accounting_period WHERE id = NEW.id);
    SELECT RAISE(ABORT, 'period_not_next')
    WHERE NEW.period IS NOT coalesce(
        (SELECT strftime('%Y-%m', max(period) || '-01', '+1 month') FROM accounting_period),
        (SELECT substr(opened_on, 1, 7) FROM company));
END;

CREATE TRIGGER accounting_period_update BEFORE UPDATE ON accounting_period
BEGIN
    SELECT RAISE(ABORT, 'period_locked')
    WHERE OLD.status <> 'open' OR NEW.id IS NOT OLD.id OR NEW.period IS NOT OLD.period;
    SELECT RAISE(ABORT, 'period_earlier_open')
    WHERE NEW.status = 'closed'
      AND EXISTS (SELECT 1 FROM accounting_period WHERE status = 'open' AND period < OLD.period);
    SELECT RAISE(ABORT, 'period_has_drafts')
    WHERE NEW.status = 'closed'
      AND EXISTS (
          SELECT 1 FROM voucher
          WHERE status = 'draft' AND voucher_date BETWEEN OLD.period || '-01' AND OLD.period || '-31');
END;

CREATE TRIGGER accounting_period_delete BEFORE DELETE ON accounting_period
BEGIN
    SELECT RAISE(ABORT, 'period_locked');
END;

-- 傳票：先建草稿再過帳；期間必須存在而且開放，找不到期間也拒絕

CREATE TRIGGER voucher_insert BEFORE INSERT ON voucher
BEGIN
    SELECT RAISE(ABORT, 'voucher_must_start_as_draft') WHERE NEW.status <> 'draft';
    SELECT RAISE(ABORT, 'voucher_locked') WHERE EXISTS (SELECT 1 FROM voucher WHERE id = NEW.id);
    SELECT RAISE(ABORT, 'voucher_already_reversed')
    WHERE EXISTS (SELECT 1 FROM voucher WHERE reverses_voucher_id = NEW.reverses_voucher_id);
    SELECT RAISE(ABORT, 'voucher_before_opening')
    WHERE NEW.voucher_date < (SELECT opened_on FROM company);
    SELECT RAISE(ABORT, 'period_not_open')
    WHERE NOT EXISTS (
        SELECT 1 FROM accounting_period WHERE status = 'open' AND period = substr(NEW.voucher_date, 1, 7));
END;

CREATE TRIGGER voucher_update BEFORE UPDATE ON voucher
BEGIN
    SELECT RAISE(ABORT, 'voucher_posted') WHERE OLD.status = 'posted';
    SELECT RAISE(ABORT, 'voucher_locked')
    WHERE NEW.id IS NOT OLD.id OR NEW.reverses_voucher_id IS NOT OLD.reverses_voucher_id;
    SELECT RAISE(ABORT, 'voucher_before_opening')
    WHERE NEW.voucher_date < (SELECT opened_on FROM company);
    SELECT RAISE(ABORT, 'period_not_open')
    WHERE 2 <> (
        SELECT count(*) FROM (SELECT OLD.voucher_date AS day UNION ALL SELECT NEW.voucher_date)
        JOIN accounting_period ON status = 'open' AND period = substr(day, 1, 7));
END;

CREATE TRIGGER voucher_post BEFORE UPDATE ON voucher WHEN OLD.status = 'draft' AND NEW.status = 'posted'
BEGIN
    SELECT RAISE(ABORT, 'voucher_too_few_lines')
    WHERE (SELECT count(*) FROM voucher_line WHERE voucher_id = OLD.id) < 2;
    SELECT RAISE(ABORT, 'voucher_unbalanced')
    WHERE (SELECT sum(debit) - sum(credit) FROM voucher_line WHERE voucher_id = OLD.id) <> 0;
    SELECT RAISE(ABORT, 'voucher_number_not_next')
    WHERE NEW.number_year IS NOT CAST(substr(NEW.voucher_date, 1, 4) AS INTEGER)
       OR NEW.number_seq IS NOT 1 + coalesce(
              (SELECT max(number_seq) FROM voucher WHERE number_year = NEW.number_year), 0);
END;

-- 沖銷傳票過帳時，必須和原傳票逐筆相反
CREATE TRIGGER voucher_post_reversal BEFORE UPDATE ON voucher
WHEN OLD.status = 'draft' AND NEW.status = 'posted' AND NEW.reverses_voucher_id IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'reversal_target_invalid')
    WHERE NOT EXISTS (
        SELECT 1 FROM voucher
        WHERE id = NEW.reverses_voucher_id AND status = 'posted' AND reverses_voucher_id IS NULL);
    SELECT RAISE(ABORT, 'reversal_before_original')
    WHERE NEW.voucher_date < (SELECT voucher_date FROM voucher WHERE id = NEW.reverses_voucher_id);
    SELECT RAISE(ABORT, 'reversal_mismatch')
    WHERE EXISTS (
        SELECT line_no, account_id, debit, credit, currency, foreign_amount, exchange_rate_e8
        FROM voucher_line WHERE voucher_id = NEW.id
        EXCEPT
        SELECT line_no, account_id, credit, debit, currency, foreign_amount, exchange_rate_e8
        FROM voucher_line WHERE voucher_id = NEW.reverses_voucher_id)
       OR (SELECT count(*) FROM voucher_line WHERE voucher_id = NEW.id)
          <> (SELECT count(*) FROM voucher_line WHERE voucher_id = NEW.reverses_voucher_id);
END;

CREATE TRIGGER voucher_delete BEFORE DELETE ON voucher
BEGIN
    SELECT RAISE(ABORT, 'voucher_posted') WHERE OLD.status = 'posted';
END;

-- 分錄：只能在草稿上異動。草稿一定在開放的期間，因為有草稿就不能關帳

CREATE TRIGGER voucher_line_insert BEFORE INSERT ON voucher_line
BEGIN
    SELECT RAISE(ABORT, 'voucher_posted')
    WHERE NOT EXISTS (SELECT 1 FROM voucher WHERE id = NEW.voucher_id AND status = 'draft');
    SELECT RAISE(ABORT, 'line_locked')
    WHERE EXISTS (SELECT 1 FROM voucher_line WHERE id = NEW.id);
    SELECT RAISE(ABORT, 'account_missing')
    WHERE NOT EXISTS (SELECT 1 FROM account WHERE id = NEW.account_id);
END;

CREATE TRIGGER voucher_line_update BEFORE UPDATE ON voucher_line
BEGIN
    SELECT RAISE(ABORT, 'voucher_posted')
    WHERE NOT EXISTS (SELECT 1 FROM voucher WHERE id = OLD.voucher_id AND status = 'draft');
    SELECT RAISE(ABORT, 'line_locked')
    WHERE NEW.id IS NOT OLD.id OR NEW.voucher_id IS NOT OLD.voucher_id;
    SELECT RAISE(ABORT, 'account_missing')
    WHERE NOT EXISTS (SELECT 1 FROM account WHERE id = NEW.account_id);
END;

CREATE TRIGGER voucher_line_delete BEFORE DELETE ON voucher_line
BEGIN
    SELECT RAISE(ABORT, 'voucher_posted')
    WHERE EXISTS (SELECT 1 FROM voucher WHERE id = OLD.voucher_id AND status = 'posted');
END;
