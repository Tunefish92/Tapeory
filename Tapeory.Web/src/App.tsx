import { BrowserRouter, Navigate, Route, Routes } from "react-router-dom";
import { DashboardPage } from "./DashboardPage";
import { EditorPage } from "./editor/EditorPage";
import { TemplatesListPage } from "./editor/TemplatesListPage";
import { AppLayout } from "./layout/AppLayout";
import { PrintTemplatePage } from "./printing/PrintTemplatePage";
import { BulkPrintPage } from "./printing/BulkPrintPage";
import { PrintJobDetailPage } from "./printing/PrintJobDetailPage";
import { PrintJobsListPage } from "./printing/PrintJobsListPage";
import { PrintersPage } from "./printers/PrintersPage";
import { AboutPage } from "./settings/AboutPage";
import { SettingsPage } from "./settings/SettingsPage";
import { SetupGate } from "./setup/SetupGate";
import { AuthGate } from "./auth/AuthGate";
import { useAuth } from "./auth/AuthContext";
import { SignInRequired } from "./auth/SignInRequired";

export function App() {
  return (
    <SetupGate>
      <AuthGate>
      <BrowserRouter>
        <AppLayout>
          <AppRoutes />
        </AppLayout>
      </BrowserRouter>
      </AuthGate>
    </SetupGate>
  );
}

/** The pages. A guest has only those to design and print labels. */
export function AppRoutes() {
  const { isGuest } = useAuth();

  if (isGuest) {
    return (
      <Routes>
        <Route path="/" element={<Navigate to="/templates" replace />} />
        <Route path="/templates" element={<TemplatesListPage />} />
        <Route path="/templates/new" element={<EditorPage />} />
        <Route path="/templates/:id/edit" element={<EditorPage />} />
        <Route path="/templates/:id/print" element={<PrintTemplatePage />} />
        <Route path="/templates/:id/bulk-print" element={<BulkPrintPage />} />
        <Route path="/print-jobs/:id" element={<PrintJobDetailPage />} />
        <Route path="*" element={<SignInRequired />} />
      </Routes>
    );
  }

  return (
    <Routes>
      <Route path="/" element={<DashboardPage />} />
      <Route path="/templates" element={<TemplatesListPage />} />
      <Route path="/templates/new" element={<EditorPage />} />
      <Route path="/templates/:id/edit" element={<EditorPage />} />
      <Route path="/templates/:id/print" element={<PrintTemplatePage />} />
      <Route path="/templates/:id/bulk-print" element={<BulkPrintPage />} />
      <Route path="/print-jobs" element={<PrintJobsListPage />} />
      <Route path="/print-jobs/:id" element={<PrintJobDetailPage />} />
      <Route path="/printers" element={<PrintersPage />} />
      <Route path="/settings" element={<SettingsPage />} />
      <Route path="/about" element={<AboutPage />} />
    </Routes>
  );
}
