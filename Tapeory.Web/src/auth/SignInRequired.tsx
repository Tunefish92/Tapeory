import { useTranslation } from "react-i18next";
import { useAuth } from "./AuthContext";

/** What a guest gets on every page that needs an account. Signing in leads on to that page. */
export function SignInRequired() {
  const { t } = useTranslation();
  const { startSigningIn } = useAuth();

  return (
    <section className="page-enter">
      <p>{t("auth.guestNeedsAccount")}</p>
      <button type="button" className="btn btn-primary" onClick={startSigningIn}>
        {t("auth.signIn")}
      </button>
    </section>
  );
}
