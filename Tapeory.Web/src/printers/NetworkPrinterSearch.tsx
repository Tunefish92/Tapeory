import { useState } from "react";
import { useTranslation } from "react-i18next";
import { findNetworkPrinters, type NetworkPrinterInfo, type PrinterResponse } from "../api/printers";

/** The saved printer at this address, whether it was added by address or by host name. */
function savedAs(found: NetworkPrinterInfo, printers: PrinterResponse[]): PrinterResponse | undefined {
  const host = found.hostName?.toLowerCase();
  const names = host ? [found.address, host, `${host}.local`] : [found.address];

  return printers.find(
    (printer) =>
      (printer.connectionType === "IpAddress" || printer.connectionType === "Hostname") &&
      names.includes(printer.address?.toLowerCase() ?? ""),
  );
}

/** Asks the server which label printers answer on its network, and offers them to choose from. */
export function NetworkPrinterSearch({
  printers,
  chosenAddress,
  onChoose,
}: {
  /** The printers already added, apart from the one being edited. */
  printers: PrinterResponse[];
  /** The address in the form, to mark the printer that has it. */
  chosenAddress: string;
  onChoose: (found: NetworkPrinterInfo) => void;
}) {
  const { t } = useTranslation();
  const [searching, setSearching] = useState(false);
  const [found, setFound] = useState<NetworkPrinterInfo[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function search() {
    setSearching(true);
    setFound(null);
    setError(null);

    try {
      setFound(await findNetworkPrinters());
    } catch (err) {
      setError(err instanceof Error ? err.message : t("printers.networkSearchErrorFallback"));
    } finally {
      setSearching(false);
    }
  }

  return (
    <div className="printer-form__field">
      <button type="button" className="printer-search__button" onClick={search} disabled={searching}>
        {searching ? t("printers.networkSearching") : t("printers.networkSearch")}
      </button>

      {error && <p role="alert">{error}</p>}

      <div role="status">
        {found?.length === 0 && <span className="printer-form__hint">{t("printers.networkSearchNone")}</span>}
      </div>

      {found && found.length > 0 && (
        <ul className="printer-search__results" aria-label={t("printers.networkSearchResults")}>
          {found.map((printer) => {
            const saved = savedAs(printer, printers);

            return (
              <li key={`${printer.address}:${printer.port}`}>
                <button
                  type="button"
                  onClick={() => onChoose(printer)}
                  disabled={Boolean(saved)}
                  aria-pressed={printer.address === chosenAddress}
                >
                  <span>{printer.name}</span>
                  <span className="printer-form__hint">
                    {[printer.address, printer.hostName].filter(Boolean).join(" · ")}
                  </span>
                  {saved && (
                    <span className="printer-form__hint">{t("printers.networkSearchSaved", { name: saved.name })}</span>
                  )}
                </button>
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}
