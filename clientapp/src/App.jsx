import React, { useEffect, useState } from 'react';
import { BrowserRouter, Route, Routes, useLocation } from 'react-router-dom';
import { LogIn, ShieldCheck } from 'lucide-react';
import { apiFetch } from './api';
import Layout from './components/Layout';
import DashboardPage from './pages/DashboardPage';
import FormsListPage from './pages/FormsListPage';
import FormDesignerPage from './pages/FormDesignerPage';
import SubmissionsPage from './pages/SubmissionsPage';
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

function LoginGate({ onLoggedIn, notify }) {
  const [email, setEmail] = useState('admin@minisso.dev');
  const [password, setPassword] = useState('');
  const [loading, setLoading] = useState(false);

  const submit = async (e) => {
    e.preventDefault();
    setLoading(true);
    try {
      await apiFetch('/api/auth/login', { method: 'POST', body: JSON.stringify({ email, password }) });
      const sess = await apiFetch('/api/auth/session');
      notify?.(true, `Đăng nhập thành công (${sess.email || email}).`);
      onLoggedIn(sess);
    } catch (err) {
      notify?.(false, err.message);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div style={{ maxWidth: 440, margin: '40px auto' }}>
      <div className="card">
        <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 12 }}>
          <div style={{ width: 38, height: 38, borderRadius: 10, background: 'var(--brand)', color: '#fff', display: 'grid', placeItems: 'center' }}>
            <ShieldCheck size={20} />
          </div>
          <div>
            <h2 style={{ margin: 0 }}>Đăng nhập Hệ thống MiniForm</h2>
            <div className="muted">Xác thực SSO tập trung để quản trị Biểu mẫu &amp; Phê duyệt</div>
          </div>
        </div>
        <form onSubmit={submit}>
          <div className="field-group">
            <label>Email tài khoản</label>
            <input type="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
          </div>
          <div className="field-group">
            <label>Mật khẩu</label>
            <input type="password" required value={password} onChange={(e) => setPassword(e.target.value)} placeholder="Nhập mật khẩu SSO..." />
          </div>
          <button type="submit" className="btn" style={{ width: '100%', marginTop: 8 }} disabled={loading}>
            <LogIn size={15} /> {loading ? 'Đang xác thực...' : 'Đăng nhập SSO'}
          </button>
        </form>
      </div>
    </div>
  );
}

function AppShell() {
  const [session, setSession] = useState({ authenticated: false, checked: false });
  const [orgs, setOrgs] = useState([]);
  const [toast, setToast] = useState(null);
  const [showLoginModal, setShowLoginModal] = useState(false);
  const location = useLocation();

  const notify = (ok, msg) => {
    setToast({ ok, msg });
    setTimeout(() => setToast((cur) => (cur?.msg === msg ? null : cur)), 4200);
  };

  const loadSession = async () => {
    try {
      const s = await apiFetch('/api/auth/session');
      setSession({ ...s, checked: true });
      if (s.authenticated) {
        const o = await apiFetch('/api/orgs').catch(() => ({ items: [] }));
        setOrgs(o.items || []);
      }
    } catch {
      setSession({ authenticated: false, checked: true });
    }
  };

  useEffect(() => { loadSession(); }, []);

  const handleLogout = async () => {
    await apiFetch('/api/auth/logout', { method: 'POST' }).catch(() => {});
    setSession({ authenticated: false, checked: true });
    setOrgs([]);
    notify(true, 'Đã đăng xuất.');
  };

  const handleSwitchOrg = async (apiKey) => {
    if (!apiKey) return;
    document.cookie = `org_key=${encodeURIComponent(apiKey)}; path=/; max-age=2592000; SameSite=Lax`;
    window.location.reload();
  };

  const isPublicShareRoute = location.pathname.startsWith('/f/') || location.pathname.startsWith('/public/');

  return (
    <>
      {isPublicShareRoute ? (
        <Routes>
          <Route path="/f/:slug" element={<PublicFormPage standalone notify={notify} />} />
          <Route path="/public/:slug" element={<PublicFormPage standalone notify={notify} />} />
        </Routes>
      ) : (
        <Layout
          session={session}
          orgs={orgs}
          onOpenLogin={() => setShowLoginModal(true)}
          onLogout={handleLogout}
          onSwitchOrg={handleSwitchOrg}
          notify={notify}
        >
          {!session.checked ? (
            <div className="card">Đang kiểm tra phiên đăng nhập...</div>
          ) : !session.authenticated ? (
            <LoginGate onLoggedIn={(s) => { setSession({ ...s, checked: true }); loadSession(); }} notify={notify} />
          ) : (
            <Routes>
              <Route path="/" element={<DashboardPage notify={notify} />} />
              <Route path="/inbox" element={<SubmissionsPage inboxMode notify={notify} />} />
              <Route path="/reports" element={<BiReportsPage notify={notify} />} />
              <Route path="/forms" element={<FormsListPage notify={notify} />} />
              <Route path="/designer" element={<FormDesignerPage notify={notify} />} />
              <Route path="/designer/:id" element={<FormDesignerPage notify={notify} />} />
              <Route path="/submissions" element={<SubmissionsPage notify={notify} />} />
              <Route path="/public-runner" element={<PublicFormPage notify={notify} />} />
              <Route path="/masters/categories" element={<FormCategoriesPage notify={notify} />} />
              <Route path="/masters/templates" element={<SerialTemplatesPage notify={notify} />} />
              <Route path="/masters/workflows" element={<WorkflowsPage notify={notify} />} />
              <Route path="/masters/org-units" element={<OrgUnitsPage notify={notify} />} />
              <Route path="/masters/organizations" element={<OrganizationsPage notify={notify} />} />
              <Route path="/masters/sla-policies" element={<SlaPoliciesPage notify={notify} />} />
              <Route path="/masters/lookups" element={<LookupsPage notify={notify} />} />
              <Route path="/masters/delegations" element={<DelegationsPage notify={notify} />} />
              <Route path="/masters/authority-matrix" element={<AuthorityMatrixPage notify={notify} />} />
              <Route path="/masters/webhooks-roles" element={<WebhooksRolesPage notify={notify} />} />
              <Route path="*" element={<DashboardPage notify={notify} />} />
            </Routes>
          )}
        </Layout>
      )}

      {showLoginModal && !session.authenticated && (
        <div className="modal-backdrop" onClick={() => setShowLoginModal(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <strong>Đăng nhập SSO</strong>
              <button type="button" className="btn ghost xs" onClick={() => setShowLoginModal(false)}>Đóng</button>
            </div>
            <div className="modal-body">
              <LoginGate onLoggedIn={(s) => { setShowLoginModal(false); setSession({ ...s, checked: true }); loadSession(); }} notify={notify} />
            </div>
          </div>
        </div>
      )}

      {toast && (
        <div className={`toast ${toast.ok ? 'ok' : 'err'}`}>{toast.msg}</div>
      )}
    </>
  );
}

export default function App() {
  return (
    <BrowserRouter>
      <AppShell />
    </BrowserRouter>
  );
}
