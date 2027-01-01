import React, { useEffect, useMemo, useState } from 'react';
import { useSuiteChrome, useSuiteMotionPolicy } from './suiteMotion.jsx';
import { NavLink, useLocation, useNavigate } from 'react-router-dom';
import {
  Globe, FileSpreadsheet, Printer, LogOut, LogIn, ShieldCheck, ClipboardList
} from 'lucide-react';
import {
  useVinaPageExportContext,
  VinaNotifBell,
  VinaLanguageSwitcher,
  VinaSkyTopbar
} from '../vinacore-ui';
import { ModalBackdrop } from './BackdropOverlay';

const NAV_GROUPS = [
  {
    id: 'overview',
    label: 'Tổng quan & Báo cáo',
    items: [
      { id: 'home', to: '/', label: 'Tổng quan Điều hành', end: true },
      { id: 'reports', to: '/reports', label: 'Báo cáo & Điểm nghẽn xử lý' },
      { id: 'organizations', to: '/masters/organizations', label: 'Tổ chức & Đơn vị sử dụng' },
      { id: 'webhooks-roles', to: '/masters/webhooks-roles', label: 'Webhook & Phân quyền' }
    ]
  },
  {
    id: 'design',
    label: 'Biểu mẫu & Thiết kế',
    items: [
      { id: 'forms', to: '/forms', label: 'Danh mục Biểu mẫu' },
      { id: 'designer', to: '/designer', label: 'Thiết kế Form kéo-thả' },
      { id: 'categories', to: '/masters/categories', label: 'Nhóm Biểu mẫu' },
      { id: 'lookups', to: '/masters/lookups', label: 'Từ điển Dữ liệu Lookup' },
      { id: 'templates', to: '/masters/templates', label: 'Dải số Phôi & Ấn chỉ' }
    ]
  },
  {
    id: 'workflows',
    label: 'Quy trình & Phân quyền duyệt',
    items: [
      { id: 'workflows', to: '/masters/workflows', label: 'Quy trình Phê duyệt' },
      { id: 'authority-matrix', to: '/masters/authority-matrix', label: 'Ma trận Thẩm quyền' },
      { id: 'sla-policies', to: '/masters/sla-policies', label: 'Thời hạn xử lý & Nhắc quá hạn' },
      { id: 'org-units', to: '/masters/org-units', label: 'Phòng ban & Nhóm duyệt' },
      { id: 'delegations', to: '/masters/delegations', label: 'Ủy quyền Phê duyệt' }
    ]
  },
  {
    id: 'submissions',
    label: 'Nộp phiếu & Duyệt hồ sơ',
    items: [
      { id: 'public-runner', to: '/public-runner', label: 'Khởi tạo & Nộp Phiếu' },
      { id: 'inbox', to: '/inbox', label: 'Hộp thư Cần tôi duyệt' },
      { id: 'submissions', to: '/submissions', label: 'Hồ sơ đã nộp & Quá hạn' }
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
  const chromeRef = useSuiteChrome();
  const motionPolicy = useSuiteMotionPolicy();
  const location = useLocation();
  const navigate = useNavigate();
  const [exporting, setExporting] = useState('');
  const [accountOpen, setAccountOpen] = useState(false);
  const { exportConfig } = useVinaPageExportContext();

  useEffect(() => {
    setExporting('');
  }, [location.pathname]);

  const topbarGroups = useMemo(() => NAV_GROUPS, []);

  const currentOrg = orgs.find((o) => o.current) || orgs[0];

  const pageTitle = useMemo(() => {
    for (const g of NAV_GROUPS) {
      for (const it of g.items) {
        if (it.end ? location.pathname === it.to : location.pathname.startsWith(it.to)) {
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

  return (
    <div ref={chromeRef} className="vsky-shell form-motion-root" data-suite-motion-root="" data-form-motion={(motionPolicy & 2) ? "on" : "off"}>
      <VinaSkyTopbar
        brandName="MiniForm"
        brandSub="Enterprise"
        brandMark="MF"
        brandIcon={<ClipboardList size={21} strokeWidth={1.9} aria-hidden="true" />}
        onBrandClick={() => navigate('/')}
        groups={topbarGroups}
        activePath={location.pathname}
        onNavigate={(item) => item?.to && navigate(item.to)}
        showAppSwitcher={true}
        rightSlot={(
          <>
            <NavLink to="/f/de-nghi-tam-ung" className="mf-top-btn mf-top-btn-public" aria-label="Biểu mẫu công khai" title="Mở thử biểu mẫu công khai">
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
                  aria-label="Thông tin tài khoản và tổ chức MiniSSO"
                  onClick={() => setAccountOpen(true)}
                  title="Thông tin tài khoản & Tổ chức MiniSSO"
                >
                  <ShieldCheck size={15} strokeWidth={1.85} aria-hidden="true" />
                  <span className="mf-top-user-label">
                    {session.tenant ? `[${session.tenant}] ` : ''}{session.name || session.email || 'Tài khoản'}
                  </span>
                </button>
                <button type="button" className="mf-top-btn mf-top-logout" aria-label="Đăng xuất SSO" onClick={onLogout} title="Đăng xuất SSO">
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
          </>
        )}
      />

      <main className="vsky-main form-management">
        <div className="mf-subbar no-print">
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
                  value={currentOrg?.id || ''}
                  onChange={(e) => onSwitchOrg?.(e.target.value)}
                  style={{ padding: '4px 8px', fontSize: 12 }}
                >
                  {orgs.map((o) => (
                    <option key={o.id} value={o.id}>{o.name} ({o.orgCode || 'ORG'})</option>
                  ))}
                </select>
              </label>
            )}
          </div>
        </div>

        <div className="mf-content">{children}</div>
      </main>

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
