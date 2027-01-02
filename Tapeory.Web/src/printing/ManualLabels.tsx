import { useState } from "react";
import { useTranslation } from "react-i18next";
import { type BulkRow, type FieldInfo, parseQuantity } from "./bulkPrint";

const MAX_ROWS = 100;
type Props = {
  fields: FieldInfo[];
  draft: string[][];
  onChange: (draft: string[][]) => void;
  onCheck: (rows: BulkRow[]) => void;
};

export function ManualLabels({ fields, draft, onChange, onCheck }: Props) {
  const { t } = useTranslation();
  const [pasteError, setPasteError] = useState(false);
  const names = fields.map((field) => field.label || field.name);
  const columns = [...names, t("printing.bulk.check.columnCopies")];
  const rowName = (i: number) => t("printing.bulk.check.columnRow") + " " + (i + 1);

  function write(row: number, col: number, block: string[][]) {
    // A paste into the label fields must never turn a stray column into a print quantity.
    const end = col === fields.length ? columns.length : fields.length;
    if (row + block.length > MAX_ROWS || block.some((cells) => col + cells.length > end)) {
      setPasteError(true);
      return;
    }
    setPasteError(false);
    const next = draft.slice();
    block.forEach((cells, offset) => {
      const copy = [...(next[row + offset] ?? [])];
      cells.forEach((text, i) => { copy[col + i] = text; });
      next[row + offset] = copy;
    });
    onChange(next);
  }

  const labels: BulkRow[] = [];
  let invalid = false;
  const tableRows = draft.map((cells, row) => {
    const used = fields.some((_, i) => cells[i]?.trim());
    const copiesText = cells[fields.length]?.trim() ?? "";
    // Only decimal digits in the grid: a pasted product code like 1E2 is not 100 copies.
    const quantity = /^\d*$/.test(copiesText)
      ? parseQuantity(copiesText)
      : { quantity: 1, quantityError: true };
    const value = (i: number) => cells[i] || fields[i].defaultValue || "";
    if (used) {
      const values = Object.fromEntries(fields.map((field, i) => [field.name, value(i)]));
      labels.push({ fileRow: row + 1, values, ...quantity });
    }

    return (
      <tr key={row}>
        <th scope="row">{row + 1}</th>
        {columns.map((name, col) => {
          const copies = col === fields.length;
          const missing = !copies && fields[col].required && !value(col).trim();
          const error = used && (copies ? quantity.quantityError : missing);
          if (error) invalid = true;
          return (
            <td key={col} className={copies ? "manual-qty" : ""}>
              <label>
                <span>{name}</span>
                <input
                  aria-label={rowName(row) + " · " + name}
                  aria-invalid={error}
                  inputMode={copies ? "numeric" : "text"}
                  autoComplete="off"
                  placeholder={copies ? "1" : fields[col].defaultValue || (fields[col].required ? t("editor.properties.required") : "")}
                  value={cells[col] ?? ""}
                  onKeyDown={(event) => {
                    if (event.key !== "Enter" || event.nativeEvent.isComposing) return;
                    event.preventDefault();
                    const table = event.currentTarget.closest("table");
                    const next = row + (event.shiftKey ? -1 : 1);
                    if (!table || next < 0 || next >= MAX_ROWS) return;
                    if (next === draft.length) onChange([...draft, []]);
                    requestAnimationFrame(() => table.tBodies[0]?.rows[next]?.cells[col + 1]?.querySelector("input")?.focus());
                  }}
                  onChange={(event) => write(row, col, [[event.target.value]])}
                  onPaste={(event) => {
                    const text = event.clipboardData.getData("text/plain");
                    if (!/[\r\n\t]/.test(text)) return;
                    event.preventDefault();
                    const lines = text.replace(/\r\n?/g, "\n").replace(/\n$/, "").split("\n", MAX_ROWS + 1);
                    write(row, col, lines.map((line) => line.split("\t", columns.length + 1)));
                  }}
                />
              </label>
            </td>
          );
        })}
        <td className="manual-tools">
          <button type="button" className="btn" disabled={draft.length >= MAX_ROWS}
            aria-label={t("templates.duplicate") + " · " + rowName(row)}
            title={t("templates.duplicate")}
            onClick={() => onChange([...draft.slice(0, row + 1), [...cells], ...draft.slice(row + 1)])}>⧉</button>
          <button type="button" className="btn" aria-label={t("common.delete") + " · " + rowName(row)}
            title={t("common.delete")}
            onClick={() => onChange(draft.length === 1 ? [[]] : draft.filter((_, i) => row !== i))}>×</button>
        </td>
      </tr>
    );
  });

  return (
    <>
      <p className="bulk-card__intro">{t("printing.bulk.manual.hint")}</p>
      <div className="table-scroll">
        <table className="manual-grid">
          <thead><tr><th>#</th>{columns.map((name, i) => <th key={i}>{name}</th>)}<th /></tr></thead>
          <tbody>{tableRows}</tbody>
        </table>
      </div>
      {pasteError && <p role="alert">{t("printing.bulk.manual.pasteError", { count: MAX_ROWS })}</p>}
      {labels.some((row) => row.quantityError) && <p role="alert">{t("printing.bulk.check.quantityInvalid")}</p>}
      <div className="print-form__actions">
        <button type="button" className="btn" disabled={draft.length >= MAX_ROWS}
          onClick={() => onChange([...draft, []])}>+ {t("printing.bulk.manual.add")}</button>
        <button type="button" className="btn btn-primary" disabled={invalid || labels.length === 0}
          onClick={() => onCheck(labels)}>{t("printing.bulk.match.continue")}</button>
      </div>
    </>
  );
}
