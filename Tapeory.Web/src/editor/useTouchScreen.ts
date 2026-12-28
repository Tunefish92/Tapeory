import { useSyncExternalStore } from "react";

const QUERY = "(pointer: coarse)";

const query = () => (typeof window.matchMedia === "function" ? window.matchMedia(QUERY) : null);

function subscribe(onChange: () => void) {
  const list = query();
  list?.addEventListener("change", onChange);
  return () => list?.removeEventListener("change", onChange);
}

/** Whether the main way to point at things is a finger. False where that can't be told (jsdom). */
export function useTouchScreen(): boolean {
  return useSyncExternalStore(subscribe, () => query()?.matches ?? false);
}
