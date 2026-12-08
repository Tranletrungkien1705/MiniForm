import React, { useEffect, useMemo, useState } from 'react';
import { NavLink, useLocation, useNavigate } from 'react-router-dom';
import {
  LayoutDashboard, Inbox, BarChart3, FileText, PenTool, ClipboardList, Globe,
  FolderKanban, Ticket, GitBranch, Building2, Landmark, Clock, BookOpen, UserCheck,
  ShieldAlert, Webhook, FileSpreadsheet, Printer, PanelLeftClose, PanelLeftOpen, LogOut, LogIn, ShieldCheck
} from 'lucide-react';
import { downloadFile } from '../api';

const NAV_GROUPS = [
  {
    group: 'Tầng 1 · Danh mục & Thiết kế Form (B1–B2)',
    items: [
      { to: '/forms', label: 'Danh mục Biểu mẫu', icon: FileText },
      { to: '/designer', label: 'Thiết kế Form kéo-thả', icon: PenTool },
      { to: '/masters/categories', label: 'Nhóm Biểu mẫu', icon: FolderKanban },
      { to: '/masters/lookups', label: 'Từ điển Dữ liệu Lookup', icon: BookOpen },
      { to: '/masters/templates', label: 'Dải số Phôi & Ấn chỉ', icon: Ticket }
    ]
  },
  {
    group: 'Tầng 2 · Ma trận Thẩm quyền & SLA (B3)',
    items: [
      { to: '/masters/workflows', label: 'Quy trình Phê duyệt', icon: GitBranch },
      { to: '/masters/authority-matrix', label: 'Ma trận Thẩm quyền', icon: ShieldAlert },
      { to: '/masters/sla-policies', label: 'Chính sách SLA & Leo thang', icon: Clock },
      { to: '/masters/org-units', label: 'Phòng ban & Nhóm duyệt', icon: Building2 },
      { to: '/masters/delegations', label: 'Ủy quyền Phê duyệt', icon: UserCheck }
    ]
  },
  {
    group: 'Tầng 3 · Nộp phiếu, Duyệt & Leo thang (B4–B6)',
    items: [
      { to: '/public-runner', label: 'Khởi tạo & Nộp Phiếu', icon: Globe },
      { to: '/inbox', label: 'Hộp thư Cần tôi duyệt', icon: Inbox },
      { to: '/submissions', label: 'Hồ sơ nộp & Leo thang SLA', icon: ClipboardList }
    ]
  },
  {
    group: 'Tầng 4 · Điều hành & Báo cáo BI (B7)',
    items: [
      { to: '/', label: 'Tổng quan Điều hành (Pipeline)', icon: LayoutDashboard, exact: true },
      { to: '/reports', label: 'Báo cáo TAT, Điểm nghẽn & BI', icon: BarChart3 },
      { to: '/masters/organizations', label: 'Tổ chức & Multi-Tenant', icon: Landmark },
      { to: '/masters/webhooks-roles', label: 'Webhook & Phân quyền', icon: Webhook }
    ]
  }
];

export default function Layout({ session, orgs = [], onOpenLogin, onOpenConsent, onLogout, onSwitchOrg, notify, children }) {
  const [collapsed, setCollapsed] = useState(false);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  const [menuQuery, setMenuQuery] = useState('');
  const [exporting, setExporting] = useState('');
  const location = useLocation();
  const navigate = useNavigate();

  useEffect(() => {
    setMobileNavOpen(false);
  }, [location.pathname]);

  const filteredGroups = useMemo(() => {
    const q = menuQuery.trim().toLowerCase();
    if (!q) return NAV_GROUPS;
    return NAV_GROUPS.map((g) => ({
      ...g,
      items: g.items.filter((i) => i.label.toLowerCase().includes(q))
    })).filter((g) => g.items.length > 0);
  }, [menuQuery]);

  const currentOrg = orgs.find((o) => o.current) || orgs[0];

  const handleGlobalExcel = async () => {
    if (!session?.authenticated) {
      notify?.(false, 'Vui lòng đăng nhập SSO trước khi xuất báo cáo Excel.');
      onOpenLogin?.();
      return;
    }
    try {
      setExporting('xlsx');
      await downloadFile('/api/v1/export/forms.xlsx', 'miniform-bieu-mau.xlsx');
      notify?.(true, 'Đã tải xuống tệp Excel (.xlsx) tổng hợp.');
    } catch (e) {
      notify?.(false, e.message);
    } finally {
      setExporting('');
    }
  };

  const handleGlobalPdf = async () => {
    if (!session?.authenticated) {
      notify?.(false, 'Vui lòng đăng nhập SSO trước khi in / tải báo cáo PDF.');
      onOpenLogin?.();
      return;
    }
    try {
      setExporting('pdf');
      await downloadFile('/api/v1/export/bi.pdf', 'miniform-bi-sla.pdf');
      notify?.(true, 'Đã tải xuống báo cáo PDF tiếng Việt.');
    } catch (e) {
      notify?.(false, e.message);
    } finally {
      setExporting('');
    }
  };

  const pageTitle = useMemo(() => {
    for (const g of NAV_GROUPS) {
      for (const it of g.items) {
        if (it.exact ? location.pathname === it.to : location.pathname.startsWith(it.to)) {
          return it.label;
        }
      }
    }
    if (location.pathname.startsWith('/designer')) return 'Thiết kế & Phiên bản Biểu mẫu';
    return 'MiniForm Enterprise';
  }, [location.pathname]);

  return (
    <div className="mf-shell">
      <header className="mf-topbar">
        <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
          <button type="button" className="mf-menu-btn" aria-label="Mở menu" onClick={() => setMobileNavOpen((v) => !v)}>☰</button>
          <div className="mf-brand" onClick={() => navigate('/')}>
            <div className="mf-brand-mark">MF</div>
            <div>
              <div className="mf-brand-name">MiniForm Enterprise</div>
              <div className="mf-brand-sub">Biểu mẫu Động · Phê duyệt Đa cấp · Kiểm toán SLA</div>
            </div>
          </div>
        </div>

        <div className="mf-top-actions">
          <button
            type="button"
            className="mf-top-btn excel"
            disabled={exporting === 'xlsx'}
            onClick={handleGlobalExcel}
            title="Xuất Excel toàn bộ Biểu mẫu & Hồ sơ (.xlsx)"
          >
            <FileSpreadsheet size={15} />
            <span>{exporting === 'xlsx' ? 'Đang xuất...' : 'Xuất Excel (.xlsx)'}</span>
          </button>

          <button
            type="button"
            className="mf-top-btn pdf"
            disabled={exporting === 'pdf'}
            onClick={handleGlobalPdf}
            title="In / Tải Báo cáo PDF tiếng Việt"
          >
            <Printer size={15} />
            <span>{exporting === 'pdf' ? 'Đang tạo PDF...' : 'In / Tải PDF'}</span>
          </button>

          <NavLink to="/f/de-nghi-tam-ung" className="mf-top-btn" title="Mở thử biểu mẫu công khai">
            <Globe size={14} /> <span>Link /f/:slug</span>
          </NavLink>

          <button type="button" className="mf-top-btn" onClick={onOpenConsent} title="Quyền riêng tư & Đồng thuận NĐ 13/2023">
            <ShieldCheck size={14} /> <span>NĐ 13/2023</span>
          </button>

          {session?.authenticated ? (
            <button type="button" className="mf-top-btn" onClick={onLogout} title="Đăng xuất">
              <LogOut size={14} />
              <span>{session.name || session.email || 'Tài khoản'}</span>
            </button>
          ) : (
            <button type="button" className="mf-top-btn" onClick={onOpenLogin}>
              <LogIn size={14} /> <span>Đăng nhập SSO</span>
            </button>
          )}
        </div>
      </header>

      <div className="mf-body">
        {mobileNavOpen && <div className="mobile-nav-backdrop" onClick={() => setMobileNavOpen(false)} />}
        <aside className={`mf-sidebar ${collapsed ? 'collapsed' : ''} ${mobileNavOpen ? 'mobile-open' : ''}`}>
          <div className="mf-sidebar-head">
            <span className="mf-sidebar-title">Điều hướng Hệ thống</span>
            <button
              type="button"
              className="mf-collapse-btn"
              onClick={() => setCollapsed((v) => !v)}
              title={collapsed ? 'Mở rộng menu' : 'Thu gọn menu'}
            >
              {collapsed ? <PanelLeftOpen size={15} /> : <PanelLeftClose size={15} />}
            </button>
          </div>

          <div className="mf-sidebar-search">
            <input
              value={menuQuery}
              onChange={(e) => setMenuQuery(e.target.value)}
              placeholder="Lọc nhanh menu..."
            />
          </div>

          <nav className="mf-nav-scroll">
            {filteredGroups.map((grp) => (
              <div key={grp.group}>
                <div className="mf-nav-group">{grp.group}</div>
                {grp.items.map((item) => {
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
                      <Icon size={16} style={{ flexShrink: 0 }} />
                      <span className="mf-nav-label">{item.label}</span>
                    </NavLink>
                  );
                })}
              </div>
            ))}
          </nav>

          <div className="mf-sidebar-foot">
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}>
              <ShieldCheck size={14} color="var(--ok)" /> React 18 SPA
            </span>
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
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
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
    </div>
  );
}
