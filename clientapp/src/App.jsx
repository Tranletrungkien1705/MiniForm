import React, { useEffect, useState } from 'react';
import { BrowserRouter, Route, Routes, useLocation } from 'react-router-dom';
import { LogIn, ShieldCheck } from 'lucide-react';
import { apiFetch } from './api';
import Layout from './components/Layout';
import { VinaCopilotDrawer } from './vinacore-ui/components/VinaCopilotDrawer.jsx';
import { VinaConsentCheckbox, submitVinaConsent, validateVinaConsentState } from './vinacore-ui/components/VinaConsentCheckbox.jsx';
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
  const [consentTier1, setConsentTier1] = useState(false);
  const [consentTier2, setConsentTier2] = useState(true);
  const [consentErr, setConsentErr] = useState(false);

  const submit = async (e) => {
    e.preventDefault();
    const consentCheck = validateVinaConsentState(consentTier1);
    if (!consentCheck.valid) {
      setConsentErr(true);
      notify?.(false, consentCheck.message || 'Vui lòng xác nhận đồng ý Mức 1 theo NĐ 13/2023/NĐ-CP.');
      return;
    }
    setLoading(true);
    try {
      await apiFetch('/api/auth/login', { method: 'POST', body: JSON.stringify({ email, password }) });
      const sess = await apiFetch('/api/auth/session');
      await submitVinaConsent('', {
        email: email.trim(),
        fullName: sess?.name || email.trim(),
        role: sess?.roles?.[0] || 'Vận hành nội bộ',
        systemCode: 'MiniForm',
        consentProfileAndLogin: consentTier1,
        consentPreferencesAndAiHistory: consentTier2
      }).catch(() => {});
      notify?.(true, `Đăng nhập thành công (${sess.email || email}).`);
      onLoggedIn(sess);
    } catch (err) {
      notify?.(false, err.message);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div style={{ maxWidth: 480, margin: '32px auto' }}>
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
          <div style={{ marginTop: 10, marginBottom: 12 }}>
            <VinaConsentCheckbox
              consentProfileAndLogin={consentTier1}
              consentPreferencesAndAiHistory={consentTier2}
              onChangeTier1={(v) => { setConsentTier1(v); if (v) setConsentErr(false); }}
              onChangeTier2={setConsentTier2}
              showError={consentErr}
              disabled={loading}
            />
          </div>
          <button type="submit" className="btn" style={{ width: '100%', marginTop: 4 }} disabled={loading || !consentTier1}>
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
  const [consentOpen, setConsentOpen] = useState(false);
  const [cEmail, setCEmail] = useState('admin@minisso.dev');
  const [cName, setCName] = useState('Quản trị Hệ thống');
  const [cTier1, setCTier1] = useState(false);
  const [cTier2, setCTier2] = useState(true);
  const [cBusy, setCBusy] = useState(false);
  const [refreshTick, setRefreshTick] = useState(0);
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
          onOpenConsent={() => {
            if (session.email) setCEmail(session.email);
            if (session.name) setCName(session.name);
            setConsentOpen(true);
          }}
          onLogout={handleLogout}
          onSwitchOrg={handleSwitchOrg}
          notify={notify}
        >
          {!session.checked ? (
            <div className="card">Đang kiểm tra phiên đăng nhập...</div>
          ) : !session.authenticated ? (
            <LoginGate onLoggedIn={(s) => { setSession({ ...s, checked: true }); loadSession(); }} notify={notify} />
          ) : (
            <Routes key={refreshTick}>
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

      {consentOpen && (
        <div className="vc-modal-backdrop" role="dialog" aria-modal="true" aria-label="Quyền riêng tư NĐ 13/2023" onClick={() => setConsentOpen(false)}>
          <div className="vc-modal" onClick={(e) => e.stopPropagation()}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 12 }}>
              <h3 style={{ margin: 0, fontSize: 16 }}>Quyền riêng tư &amp; Đồng thuận NĐ 13/2023/NĐ-CP</h3>
              <button type="button" className="vc-btn" onClick={() => setConsentOpen(false)}>Đóng</button>
            </div>
            <div className="form-grid" style={{ marginBottom: 12 }}>
              <div className="field-group">
                <label>Họ và tên *</label>
                <input value={cName} onChange={(e) => setCName(e.target.value)} />
              </div>
              <div className="field-group">
                <label>Email *</label>
                <input type="email" value={cEmail} onChange={(e) => setCEmail(e.target.value)} />
              </div>
            </div>
            <VinaConsentCheckbox
              consentProfileAndLogin={cTier1}
              consentPreferencesAndAiHistory={cTier2}
              onChangeTier1={setCTier1}
              onChangeTier2={setCTier2}
              showError={!cTier1}
              disabled={cBusy}
            />
            <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, marginTop: 14, flexWrap: 'wrap' }}>
              <a
                className="vc-btn"
                href={`/api/v1/consent/export?download=1&email=${encodeURIComponent(cEmail || session.email || 'admin@minisso.dev')}`}
                target="_blank"
                rel="noreferrer"
              >
                Tải bản sao JSON
              </a>
              <button
                type="button"
                className="vc-btn vc-btn-primary"
                disabled={cBusy || !cTier1}
                onClick={async () => {
                  setCBusy(true);
                  try {
                    await submitVinaConsent('', {
                      email: cEmail,
                      fullName: cName,
                      role: session.roles?.[0] || 'Vận hành nội bộ',
                      systemCode: 'MiniForm',
                      consentProfileAndLogin: cTier1,
                      consentPreferencesAndAiHistory: cTier2
                    });
                    notify(true, 'Đã ghi nhận đồng thuận NĐ 13/2023/NĐ-CP.');
                    setConsentOpen(false);
                  } catch (ex) {
                    notify(false, ex.message || 'Lỗi lưu đồng thuận.');
                  } finally {
                    setCBusy(false);
                  }
                }}
              >
                {cBusy ? 'Đang lưu...' : 'Xác nhận lưu đồng thuận'}
              </button>
            </div>
          </div>
        </div>
      )}

      {toast && (
        <div className={`toast ${toast.ok ? 'ok' : 'err'}`}>{toast.msg}</div>
      )}

      <VinaCopilotDrawer
        key={session.email || 'guest'}
        botName="FormCopilot"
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
          if (data?.entityCode) {
            setRefreshTick((v) => v + 1);
            notify(true, `FormCopilot đã xác nhận xử lý (${data.entityCode}).`);
          }
        }}
      />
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
