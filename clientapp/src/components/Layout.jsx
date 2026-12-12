import React, { useEffect, useMemo, useState } from 'react';
import { NavLink, useLocation, useNavigate } from 'react-router-dom';
import {
  LayoutDashboard, Inbox, BarChart3, FileText, PenTool, ClipboardList, Globe,
  FolderKanban, Ticket, GitBranch, Building2, Landmark, Clock, BookOpen, UserCheck,
  ShieldAlert, Webhook, FileSpreadsheet, Printer, LogOut, LogIn, ShieldCheck, X,
  Menu, PanelLeftClose, PanelLeftOpen, ChevronDown, ChevronRight
} from 'lucide-react';
import {
  useVinaPageExportContext,
  VinaAppSwitcherButton,
  VinaNotifBell,
  VinaLanguageSwitcher
} from '../vinacore-ui';
import { ModalBackdrop } from './BackdropOverlay';

const NAV_GROUPS = [
  {
    group: 'Biểu mẫu & Thiết kế',
    items: [
      { to: '/forms', label: 'Danh mục Biểu mẫu', icon: FileText },
      { to: '/designer', label: 'Thiết kế Form kéo-thả', icon: PenTool },
      { to: '/masters/categories', label: 'Nhóm Biểu mẫu', icon: FolderKanban },
      { to: '/masters/lookups', label: 'Từ điển Dữ liệu Lookup', icon: BookOpen },
      { to: '/masters/templates', label: 'Dải số Phôi & Ấn chỉ', icon: Ticket }
    ]
  },
  {
    group: 'Quy trình & Phân quyền duyệt',
    items: [
      { to: '/masters/workflows', label: 'Quy trình Phê duyệt', icon: GitBranch },
      { to: '/masters/authority-matrix', label: 'Ma trận Thẩm quyền', icon: ShieldAlert },
      { to: '/masters/sla-policies', label: 'Thời hạn xử lý & Nhắc quá hạn', icon: Clock },
      { to: '/masters/org-units', label: 'Phòng ban & Nhóm duyệt', icon: Building2 },
      { to: '/masters/delegations', label: 'Ủy quyền Phê duyệt', icon: UserCheck }
    ]
  },
  {
    group: 'Nộp phiếu & Duyệt hồ sơ',
    items: [
      { to: '/public-runner', label: 'Khởi tạo & Nộp Phiếu', icon: Globe },
      { to: '/inbox', label: 'Hộp thư Cần tôi duyệt', icon: Inbox },
      { to: '/submissions', label: 'Hồ sơ đã nộp & Quá hạn', icon: ClipboardList }
    ]
  },
  {
    group: 'Tổng quan & Báo cáo',
    items: [
      { to: '/', label: 'Tổng quan Điều hành', icon: LayoutDashboard, exact: true },
      { to: '/reports', label: 'Báo cáo & Điểm nghẽn xử lý', icon: BarChart3 },
      { to: '/masters/organizations', label: 'Tổ chức & Đơn vị sử dụng', icon: Landmark },
      { to: '/masters/webhooks-roles', label: 'Webhook & Phân quyền', icon: Webhook }
    ]
  }
];

// Only tabular / report / voucher screens may show page-level export buttons.
const EXPORT_ROUTE_PREFIXES = [
  '/forms', '/inbox', '/submissions', '/reports',
  '/masters/categories', '/masters/templates', '/masters/workflows', '/masters/org-units',
  '/masters/organizations', '/masters/sla-policies', '/masters/lookups',
  '/masters/delegations', '/masters/authority-matrix', '/masters/webhooks-roles'
];

export default function Layout({ session, orgs = [], onStartSsoLogin, onLogout, onSwitchOrg, notify, children }) {
  const location = useLocation();
  const navigate = useNavigate();
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  const [menuQuery, setMenuQuery] = useState('');
  const [exporting, setExporting] = useState('');
  const [accountOpen, setAccountOpen] = useState(false);
  const [openGroups, setOpenGroups] = useState({});
  const { exportConfig } = useVinaPageExportContext();

  useEffect(() => {
    setMobileNavOpen(false);
    setExporting('');
  }, [location.pathname]);

  const toggleGroup = (name) =>
    setOpenGroups((prev) => ({ ...prev, [name]: !prev[name] }));

  const filteredGroups = useMemo(() => {
    const q = menuQuery.trim().toLowerCase();
    if (!q) return NAV_GROUPS;
    return NAV_GROUPS.map((g) => ({
      ...g,
      items: g.items.filter((i) => i.label.toLowerCase().includes(q))
    })).filter((g) => g.items.length > 0);
  }, [menuQuery]);

  const currentOrg = orgs.find((o) => o.current) || orgs[0];

  const pageTitle = useMemo(() => {
    for (const g of NAV_GROUPS) {
      for (const it of g.items) {
        if (it.exact ? location.pathname === it.to : location.pathname.startsWith(it.to)) {
          return it.label;
        }
      }
    }
    if (location.pathname.startsWith('/submissions/')) return 'Chi tiết Hồ sơ & Phê duyệt';
    if (location.pathname.startsWith('/designer')) return 'Thiết kế & Phiên bản Biểu mẫu';
    return 'MiniForm Enterprise';
  }, [location.pathname]);

  const handleScreenExport = async (kind) => {
    if (!session?.authenticated) {
      notify?.(false, 'Vui lòng đăng nhập MiniSSO trước khi xuất tệp.');
      onStartSsoLogin?.();
      return;
    }
    const handler = kind === 'xlsx' ? exportConfig?.onExportExcel : exportConfig?.onExportPdf;
    if (!handler) {
      notify?.(false, `Màn hình "${pageTitle}" đang tải dữ liệu để xuất ${kind.toUpperCase()}.`);
      return;
    }
    try {
      setExporting(kind);
      await handler();
      notify?.(true, `Đã xuất ${kind === 'xlsx' ? 'Excel (.xlsx)' : 'PDF (.pdf)'}: ${exportConfig?.title || pageTitle}.`);
    } catch (e) {
      if (e?.message !== 'AUTH_REQUIRED') notify?.(false, e?.message || 'Xuất tệp thất bại.');
    } finally {
      setExporting('');
    }
  };

  const exportAllowed = EXPORT_ROUTE_PREFIXES.some((p) => location.pathname.startsWith(p));
  const canExportExcel = exportAllowed && !!exportConfig?.onExportExcel;
  const canExportPdf = exportAllowed && !!exportConfig?.onExportPdf;

  const ssoAuthority = session?.ssoAuthority || 'https://minisso-pw2f.onrender.com';
  const ssoPortalUrl = session?.ssoPortalUrl || `${ssoAuthority}/portal`;

  return (
    <div className="mf-shell">
      <header className="mf-topbar">
        <div className="mf-topbar-left">
          <button
            type="button"
            className="mf-menu-btn"
            aria-label="Mở menu"
            aria-expanded={mobileNavOpen}
            onClick={() => setMobileNavOpen((v) => !v)}
          >
            <Menu size={18} strokeWidth={1.85} aria-hidden="true" />
          </button>
          <button
            type="button"
            className="mf-sidebar-toggle"
            aria-label={sidebarCollapsed ? 'Mở rộng menu trái' : 'Thu gọn menu trái'}
            title={sidebarCollapsed ? 'Mở rộng menu trái' : 'Thu gọn menu trái'}
            onClick={() => setSidebarCollapsed((v) => !v)}
          >
            {sidebarCollapsed
              ? <PanelLeftOpen size={18} strokeWidth={1.85} aria-hidden="true" />
              : <PanelLeftClose size={18} strokeWidth={1.85} aria-hidden="true" />}
          </button>
          <VinaAppSwitcherButton />
          <div className="mf-brand" onClick={() => navigate('/')}>
            <div className="mf-brand-mark">MF</div>
            <div className="mf-brand-text">
              <div className="mf-brand-name">MiniForm Enterprise</div>
              <div className="mf-brand-sub">Biểu mẫu Động · Phê duyệt Đa cấp · Theo dõi thời hạn xử lý</div>
            </div>
          </div>
        </div>

        <div className="mf-top-actions">
          <NavLink to="/f/de-nghi-tam-ung" className="mf-top-btn mf-top-btn-public" title="Mở thử biểu mẫu công khai">
            <Globe size={15} strokeWidth={1.85} aria-hidden="true" />
            <span className="mf-btn-text">Biểu mẫu công khai</span>
          </NavLink>
          <VinaNotifBell />
          <VinaLanguageSwitcher />

          {session?.authenticated ? (
            <>
              <button
                type="button"
                className="mf-top-btn mf-top-user"
                onClick={() => setAccountOpen(true)}
                title="Thông tin tài khoản & Tổ chức MiniSSO"
              >
                <ShieldCheck size={15} strokeWidth={1.85} aria-hidden="true" />
                <span className="mf-top-user-label">
                  {session.tenant ? `[${session.tenant}] ` : ''}{session.name || session.email || 'Tài khoản'}
                </span>
              </button>
              <button type="button" className="mf-top-btn" onClick={onLogout} title="Đăng xuất SSO">
                <LogOut size={15} strokeWidth={1.85} aria-hidden="true" />
                <span className="mf-btn-text">Đăng xuất</span>
              </button>
            </>
          ) : (
            <button type="button" className="mf-top-btn" onClick={onStartSsoLogin}>
              <LogIn size={15} strokeWidth={1.85} aria-hidden="true" />
              <span className="mf-btn-text">Đăng nhập MiniSSO</span>
            </button>
          )}
        </div>
      </header>

      <div className="mf-body">
        {mobileNavOpen && <div className="mobile-nav-backdrop" onClick={() => setMobileNavOpen(false)} />}
        <aside className={`mf-sidebar ${sidebarCollapsed ? 'collapsed' : ''} ${mobileNavOpen ? 'mobile-open' : ''}`}>
          <div className="mf-sidebar-head">
            <span className="mf-sidebar-title">Điều hướng Hệ thống</span>
            <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
              <button
                type="button"
                className="mf-sidebar-close"
                aria-label="Đóng menu"
                onClick={() => setMobileNavOpen(false)}
              >
                <X size={15} />
              </button>
            </div>
          </div>

          <div className="mf-sidebar-search">
            <input
              value={menuQuery}
              onChange={(e) => setMenuQuery(e.target.value)}
              placeholder="Lọc nhanh menu..."
            />
          </div>

          <nav className="mf-nav-scroll">
            {filteredGroups.map((grp) => {
              const isOpen = Boolean(menuQuery.trim()) || Boolean(openGroups[grp.group]);
              return (
              <div key={grp.group} className="mf-nav-section">
                <button
                  type="button"
                  className="mf-nav-group mf-nav-group-btn"
                  aria-expanded={isOpen}
                  onClick={() => toggleGroup(grp.group)}
                >
                  <span>{grp.group}</span>
                  <span className="mf-nav-group-chev" aria-hidden="true">
                    {isOpen
                      ? <ChevronDown size={16} strokeWidth={1.85} />
                      : <ChevronRight size={16} strokeWidth={1.85} />}
                  </span>
                </button>
                {isOpen && grp.items.map((item) => {
                  const Icon = item.icon;
                  return (
                    <NavLink
                      key={item.to}
                      to={item.to}
                      end={item.exact}
                      onClick={() => setMobileNavOpen(false)}
                      className={({ isActive }) => `mf-nav-link ${isActive ? 'active' : ''}`}
                      title={item.label}
                    >
                      <Icon size={16} strokeWidth={1.85} style={{ flexShrink: 0 }} />
                      <span className="mf-nav-label">{item.label}</span>
                    </NavLink>
                  );
                })}
              </div>
              );
            })}
          </nav>

          <div className="mf-sidebar-foot">
            <a href={ssoPortalUrl} target="_blank" rel="noreferrer" style={{ color: 'var(--brand)', fontWeight: 600, textDecoration: 'none' }}>
              ← Cổng Ứng dụng
            </a>
            <span className="mono">v2.0</span>
          </div>
        </aside>

        <main className="mf-main">
          <div className="mf-subbar">
            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <span className="muted">MiniForm</span>
              <span className="muted">/</span>
              <strong style={{ fontSize: 14 }}>{pageTitle}</strong>
            </div>
            <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
              {canExportExcel && (
                <button
                  type="button"
                  className="btn success sm"
                  disabled={!!exporting}
                  onClick={() => handleScreenExport('xlsx')}
                  title={`Xuất Excel (.xlsx) · ${exportConfig?.title || pageTitle}`}
                >
                  <FileSpreadsheet size={14} />
                  <span>{exporting === 'xlsx' ? 'Đang xuất...' : 'Xuất Excel (.xlsx)'}</span>
                </button>
              )}
              {canExportPdf && (
                <button
                  type="button"
                  className="btn danger sm"
                  disabled={!!exporting}
                  onClick={() => handleScreenExport('pdf')}
                  title={`In / Tải PDF · ${exportConfig?.title || pageTitle}`}
                >
                  <Printer size={14} />
                  <span>{exporting === 'pdf' ? 'Đang tạo PDF...' : 'In / Tải PDF'}</span>
                </button>
              )}
              {orgs.length > 0 && (
                <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 12 }}>
                  <span className="muted">Tổ chức:</span>
                  <select
                    value={currentOrg?.apiKey || ''}
                    onChange={(e) => onSwitchOrg?.(e.target.value)}
                    style={{ padding: '4px 8px', fontSize: 12 }}
                  >
                    {orgs.map((o) => (
                      <option key={o.id} value={o.apiKey}>{o.name} ({o.orgCode || 'ORG'})</option>
                    ))}
                  </select>
                </label>
              )}
            </div>
          </div>

          <div className="mf-content">{children}</div>
        </main>
      </div>

      {accountOpen && session?.authenticated && (
        <ModalBackdrop onClose={() => setAccountOpen(false)}>
          <div className="modal" style={{ maxWidth: 480 }} onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <strong>Tài khoản &amp; Tổ chức (MiniSSO Tập trung)</strong>
              <button type="button" className="btn ghost xs" onClick={() => setAccountOpen(false)}>Đóng</button>
            </div>
            <div className="modal-body">
              <div style={{ display: 'grid', gap: 8, marginBottom: 14, fontSize: 13 }}>
                <div><span className="muted">Tổ chức:</span> <strong>{session.tenant || 'VinaCore'}</strong></div>
                <div><span className="muted">Người dùng:</span> <strong>{session.name || session.email || 'Chưa có tên hiển thị'}</strong></div>
                <div><span className="muted">Email:</span> <span className="mono">{session.email || 'Chưa cập nhật'}</span></div>
                <div><span className="muted">Vai trò:</span> <span className="mono">{(session.roles || []).join(', ') || 'User'}</span></div>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
                <a
                  href={`${ssoAuthority}/privacy-consent`}
                  target="_blank"
                  rel="noreferrer"
                  className="btn ghost sm"
                >
                  Quản trị tài khoản &amp; NĐ 13
                </a>
                <button
                  type="button"
                  className="btn danger sm"
                  onClick={() => {
                    setAccountOpen(false);
                    onLogout?.();
                  }}
                >
                  Đăng xuất SSO
                </button>
              </div>
            </div>
          </div>
        </ModalBackdrop>
      )}
    </div>
  );
}
