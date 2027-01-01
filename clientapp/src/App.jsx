import React, { useCallback, useEffect, useRef, useState } from 'react';
import { ClipboardList } from 'lucide-react';
import { SuitePendingStage } from './components/suiteMotion.jsx';
import './components/formMotion.css';
import { BrowserRouter, Route, Routes, useLocation } from 'react-router-dom';
import { apiFetch, setUnauthorizedHandler } from './api';
import Layout from './components/Layout';
import { VinaPageExportProvider, VinaI18nProvider, VinaRowDetailHost } from './vinacore-ui';
import { VinaCopilotDrawer } from './vinacore-ui/components/VinaCopilotDrawer.jsx';
import DashboardPage from './pages/DashboardPage';
import FormsListPage from './pages/FormsListPage';
import FormDesignerPage from './pages/FormDesignerPage';
import SubmissionsPage from './pages/SubmissionsPage';
import SubmissionDetailPage from './pages/SubmissionDetailPage';
import PublicFormPage from './pages/PublicFormPage';
import BiReportsPage from './pages/BiReportsPage';
import SerialTemplatesPage from './pages/SerialTemplatesPage';
import {
  FormCategoriesPage,
  OrgUnitsPage,
  WorkflowsPage,
  SlaPoliciesPage,
  OrganizationsPage,
  LookupsPage,
  DelegationsPage,
  AuthorityMatrixPage,
  WebhooksRolesPage
} from './pages/MastersPages';

const DEFAULT_SESSION = {
  authenticated: false,
  checked: false,
  name: null,
  email: null,
  tenant: null,
  roles: [],
  ssoAuthority: 'https://minisso-pw2f.onrender.com',
  ssoLoginUrl: '/api/auth/sso/login',
  ssoRegisterUrl: 'https://minisso-pw2f.onrender.com/register',
  ssoPortalUrl: 'https://minisso-pw2f.onrender.com/portal'
};

// Only the native checked immutable session may own the staff assistant. This is a UI lifetime
// boundary, not a replacement for backend authorization or an assertion about invisible cookie changes.
const ownerText = value => typeof value === 'string' && value.length > 0 && value === value.trim();
function formCopilotActor(session) {
  if (session?.checked !== true || session.authenticated !== true || session.revoked === true ||
    !ownerText(session.userId) || !ownerText(session.tenant) || !Array.isArray(session.roles) ||
    !session.roles.length || !session.roles.every(ownerText) || session.roles.every(role => role.toLowerCase() === 'guest')) return null;
  return JSON.stringify([session.userId, session.tenant, [...new Set(session.roles)].sort()]);
}

function AppShell() {
  const [session, setSession] = useState(DEFAULT_SESSION);
  const [orgs, setOrgs] = useState([]);
  const [toast, setToast] = useState(null);
  const [refreshTick, setRefreshTick] = useState(0);
  const [ssoError, setSsoError] = useState(() => {
    try {
      return new URLSearchParams(window.location.search).get('sso_error') || '';
    } catch {
      return '';
    }
  });
  const location = useLocation();
  const isPublicShareRoute = location.pathname.startsWith('/f/') || location.pathname.startsWith('/public/');
  const [copilotRevoked, setCopilotRevoked] = useState(false);
  const copilotRevokedRef = useRef(false);
  const copilotOwnerRef = useRef({ actor: null, epoch: 0 });
  const copilotActor = copilotRevoked || copilotRevokedRef.current || isPublicShareRoute ? null : formCopilotActor(session);
  if (copilotOwnerRef.current.actor !== copilotActor) {
    copilotOwnerRef.current = { actor: copilotActor, epoch: copilotOwnerRef.current.epoch + 1 };
  }
  const copilotOwner = copilotOwnerRef.current;
  const revokeCopilot = useCallback(() => {
    copilotRevokedRef.current = true;
    copilotOwnerRef.current = { actor: null, epoch: copilotOwnerRef.current.epoch + 1 };
    setCopilotRevoked(true);
  }, []);
  // A same-key auth signal cannot reuse old session props. Native reload establishes the next owner.
  useEffect(() => {
    window.addEventListener('vina:auth-changed', revokeCopilot);
    window.addEventListener('pagehide', revokeCopilot);
    return () => {
      window.removeEventListener('vina:auth-changed', revokeCopilot);
      window.removeEventListener('pagehide', revokeCopilot);
    };
  }, [revokeCopilot]);

  const notify = useCallback((ok, msg) => {
    setToast({ ok, msg });
    setTimeout(() => setToast((cur) => (cur?.msg === msg ? null : cur)), 4500);
  }, []);

  const startSsoLogin = useCallback(() => {
    const returnTo = `${window.location.pathname}${window.location.search}${window.location.hash}`;
    const base = session?.ssoLoginUrl || '/api/auth/sso/login';
    revokeCopilot();
    window.location.assign(`${base}?returnTo=${encodeURIComponent(returnTo)}`);
  }, [session?.ssoLoginUrl, revokeCopilot]);

  const loadSession = useCallback(async () => {
    try {
      const s = await apiFetch('/api/auth/session');
      setSession((prev) => ({ ...prev, ...s, checked: true }));
      if (s.authenticated) {
        const o = await apiFetch('/api/orgs').catch(() => ({ items: [] }));
        setOrgs(o.items || []);
      } else {
        setOrgs([]);
      }
    } catch {
      setSession({ ...DEFAULT_SESSION, checked: true });
    }
  }, []);

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const ssoErr = params.get('sso_error');
    if (ssoErr) {
      setSsoError(ssoErr);
      params.delete('sso_error');
      const clean = `${window.location.pathname}${params.toString() ? `?${params}` : ''}${window.location.hash}`;
      window.history.replaceState({}, '', clean);
    }
  }, []);

  const ssoRetrying = Boolean(
    ssoError &&
      (() => {
        try {
          return sessionStorage.getItem('vc_sso_retried') !== '1';
        } catch {
          return false;
        }
      })()
  );

  useEffect(() => {
    if (session.authenticated) {
      try { sessionStorage.removeItem('vc_sso_retried'); } catch (err) { console.warn('[MiniForm] sessionStorage remove failed:', err?.message || err); }
      return;
    }
    if (isPublicShareRoute || !session.checked) return;
    if (!ssoError) {
      startSsoLogin();
      return;
    }
    try {
      if (sessionStorage.getItem('vc_sso_retried') !== '1') {
        const t = setTimeout(() => {
          try { sessionStorage.setItem('vc_sso_retried', '1'); } catch (err) { console.warn('[MiniForm] sessionStorage set failed:', err?.message || err); }
          startSsoLogin();
        }, 1200);
        return () => clearTimeout(t);
      }
    } catch (err) {
      console.warn('[MiniForm] sessionStorage read failed:', err?.message || err);
    }
  }, [isPublicShareRoute, session.checked, session.authenticated, ssoError, startSsoLogin]);

  useEffect(() => {
    setUnauthorizedHandler(() => {
      revokeCopilot();
      setSession((s) => ({ ...s, authenticated: false }));
      notify(false, 'Phiên làm việc đã hết hạn. Vui lòng đăng nhập lại qua MiniSSO.');
    });
    loadSession();
  }, [loadSession, notify, revokeCopilot]);

  const handleLogout = async () => {
    revokeCopilot();
    let ssoLogoutUrl = null;
    try {
      const res = await apiFetch('/api/auth/logout', { method: 'POST' });
      ssoLogoutUrl = res?.ssoLogoutUrl || null;
    } catch (err) {
      console.warn('[MiniForm] logout API failed:', err?.message || err);
      notify(false, 'Không gọi được máy chủ đăng xuất, đã xóa phiên cục bộ.');
    }
    setSession({ ...DEFAULT_SESSION, checked: true });
    setOrgs([]);
    if (ssoLogoutUrl) {
      window.location.assign(ssoLogoutUrl);
    } else {
      notify(true, 'Đã đăng xuất.');
    }
  };

  const handleSwitchOrg = async (orgId) => {
    if (!orgId) return;
    revokeCopilot();
    try {
      await apiFetch(`/api/orgs/${orgId}/switch`, { method: 'POST' });
      window.location.reload();
    } catch (err) {
      notify(false, err.message);
    }
  };

  return (
    <>
      <VinaRowDetailHost />
      {isPublicShareRoute ? (
        <Routes>
          <Route path="/f/:slug" element={<PublicFormPage standalone notify={notify} />} />
          <Route path="/public/:slug" element={<PublicFormPage standalone notify={notify} />} />
        </Routes>
      ) : !session.checked || (!session.authenticated && (!ssoError || ssoRetrying)) ? (
        <SuitePendingStage label="Đang đồng bộ phiên đăng nhập tập trung MiniSSO..." brand="MiniForm" scene="session" full className="form-pending" />
      ) : !session.authenticated ? (
        <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center', background: '#0f172a', padding: 16 }}>
            <div className="card" style={{ maxWidth: 460, width: '100%', margin: 0, textAlign: 'center', padding: 28 }}>
              <div
                style={{
                  width: 52, height: 52, borderRadius: 14, background: 'var(--brand)', color: '#fff',
                  display: 'grid', placeItems: 'center', fontWeight: 800, fontSize: 18, margin: '0 auto 14px'
                }}
              >
                <ClipboardList size={28} aria-hidden="true" />
              </div>
              <h2 style={{ margin: '0 0 8px', fontSize: 19, fontWeight: 800 }}>
                MiniForm Enterprise
              </h2>
              <p className="muted" style={{ margin: '0 0 20px', lineHeight: 1.55 }}>
                Đăng nhập tập trung MiniSSO chưa hoàn tất ({ssoError}). Vui lòng thử lại.
              </p>
              <div style={{ display: 'flex', gap: 10, justifyContent: 'center', flexWrap: 'wrap' }}>
                <button type="button" className="btn" onClick={startSsoLogin} style={{ minWidth: 220 }}>
                  Đăng nhập qua MiniSSO
                </button>
              </div>
            </div>
        </div>
      ) : (
        <Layout
          session={session}
          orgs={orgs}
          onStartSsoLogin={startSsoLogin}
          onLogout={handleLogout}
          onSwitchOrg={handleSwitchOrg}
          notify={notify}
        >
            <Routes key={refreshTick}>
              <Route path="/" element={<DashboardPage notify={notify} />} />
              <Route path="/inbox" element={<SubmissionsPage inboxMode notify={notify} />} />
              <Route path="/reports" element={<BiReportsPage notify={notify} />} />
              <Route path="/forms" element={<FormsListPage notify={notify} />} />
              <Route path="/designer" element={<FormDesignerPage key="new" notify={notify} session={session} />} />
              <Route path="/designer/:id" element={<FormDesignerPage key="edit" notify={notify} session={session} />} />
              <Route path="/submissions" element={<SubmissionsPage notify={notify} />} />
              <Route path="/submissions/:id" element={<SubmissionDetailPage notify={notify} />} />
              <Route path="/public-runner" element={<PublicFormPage notify={notify} />} />
              <Route path="/masters/categories" element={<FormCategoriesPage notify={notify} session={session} />} />
              <Route path="/masters/templates" element={<SerialTemplatesPage notify={notify} />} />
              <Route path="/masters/workflows" element={<WorkflowsPage notify={notify} session={session} />} />
              <Route path="/masters/org-units" element={<OrgUnitsPage notify={notify} session={session} />} />
              <Route path="/masters/organizations" element={<OrganizationsPage notify={notify} session={session} />} />
              <Route path="/masters/sla-policies" element={<SlaPoliciesPage notify={notify} session={session} />} />
              <Route path="/masters/lookups" element={<LookupsPage notify={notify} session={session} />} />
              <Route path="/masters/delegations" element={<DelegationsPage notify={notify} session={session} />} />
              <Route path="/masters/authority-matrix" element={<AuthorityMatrixPage notify={notify} session={session} />} />
              <Route path="/masters/webhooks-roles" element={<WebhooksRolesPage notify={notify} session={session} />} />
              <Route path="*" element={<DashboardPage notify={notify} />} />
            </Routes>
        </Layout>
      )}

      {toast && (
        <div className={`toast ${toast.ok ? 'ok' : 'err'}`}>{toast.msg}</div>
      )}

      {copilotOwner.actor && <VinaCopilotDrawer
        key={copilotOwner.actor + ':' + copilotOwner.epoch}
        persistLocalHistory={false}
        historyActorUserId={session.userId}
        botName="FormCopilot"
        ssoLoginUrl="/api/auth/sso/login"
        providerLabel="Gemini 3.5 Flash AI"
        roleLabel={session.roles?.length ? session.roles.join(', ') : 'Vận hành nội bộ · Hành chính · Quản lý duyệt'}
        suggestedPrompts={[
          'Danh sách hồ sơ đang chờ tôi duyệt',
          'Tìm biểu mẫu động về tạm ứng hoặc lái thử',
          'Kiểm tra điểm nghẽn SLA và hồ sơ quá hạn',
          'Phê duyệt hồ sơ SUB-2026-0001 đạt yêu cầu'
        ]}
        welcomeMessage="Xin chào! Tôi là FormCopilot của MiniForm. Tôi hỗ trợ tra cứu hồ sơ chờ duyệt, tìm biểu mẫu động, kiểm tra điểm nghẽn SLA và duyệt/trả lại hồ sơ (luôn có Thẻ Xác Nhận trước khi ghi DB)."
        onActionConfirmed={(data) => {
          if (copilotOwnerRef.current !== copilotOwner || !copilotOwner.actor || copilotRevokedRef.current) return;
          if (data?.entityCode) {
            setRefreshTick((v) => v + 1);
            notify(true, `FormCopilot đã xác nhận xử lý (${data.entityCode}).`);
          }
        }}
      />}
    </>
  );
}

export default function App() {
  return (
    <BrowserRouter>
      <VinaI18nProvider>
        <VinaPageExportProvider>
          <AppShell />
        </VinaPageExportProvider>
      </VinaI18nProvider>
    </BrowserRouter>
  );
}
