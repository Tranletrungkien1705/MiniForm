import React, { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { FileText, Clock, CheckCircle2, AlertTriangle, Ticket, Layers, ArrowRight } from 'lucide-react';
import { apiFetch, exportTablePdf, exportTableXlsx, fmtDate, fmtVnd } from '../api';
import { HorizontalBarChart, StatusDonutChart } from '../components/Charts';
import { StatusBadge, SlaPill } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';
import { VinaWorkflowMap } from '../vinacore-ui/components/VinaWorkflowMap.jsx';

export default function DashboardPage({ notify }) {
  const [data, setData] = useState(null);
  const [pipeExtra, setPipeExtra] = useState({ authorityCount: 0, slaCount: 0, lookupsCount: 0, categoriesCount: 0 });
  const [loading, setLoading] = useState(true);
  const navigate = useNavigate();

  useEffect(() => {
    let alive = true;
    apiFetch('/api/forms/dashboard')
      .then((res) => { if (alive) setData(res); })
      .catch((e) => { if (alive) notify?.(false, e.message); })
      .finally(() => { if (alive) setLoading(false); });

    Promise.allSettled([
      apiFetch('/api/v1/masters/authority-matrix?page=1&pageSize=1'),
      apiFetch('/api/v1/masters/sla-policies?page=1&pageSize=1'),
      apiFetch('/api/v1/masters/lookups?page=1&pageSize=1'),
      apiFetch('/api/v1/masters/categories?page=1&pageSize=1')
    ]).then(([authR, slaR, lkpR, catR]) => {
      if (!alive) return;
      const cnt = (r) => (r.status === 'fulfilled' ? (r.value?.totalCount ?? (r.value?.items?.length || 0)) : 0);
      setPipeExtra({
        authorityCount: cnt(authR),
        slaCount: cnt(slaR),
        lookupsCount: cnt(lkpR),
        categoriesCount: cnt(catR)
      });
    });

    return () => { alive = false; };
  }, []);

  useVinaPageExport({
    title: 'Tổng quan Điều hành Biểu mẫu & Hồ sơ Gần nhất',
    onExportExcel: () => {
      const recent = data?.recentSubmissions || [];
      return exportTableXlsx(
        'Tổng quan Điều hành Biểu mẫu & Hồ sơ Gần nhất',
        'TongQuanDieuHanh',
        ['Mã hồ sơ', 'Mã biểu mẫu', 'Tên biểu mẫu', 'Người nộp', 'Email', 'Bước duyệt', 'Giá trị VNĐ', 'Trạng thái', 'Thời gian nộp'],
        recent.map((s) => [
          s.submissionCode, s.formCode, s.formTitle, s.submitterName, s.submitterEmail || '',
          `${s.currentStepNo || 1}/${s.totalSteps || 1}`, String(s.normalizedAmountVnd || 0), s.status, fmtDate(s.submittedAt)
        ]),
        'tong-quan-dieu-hanh-miniform'
      );
    },
    onExportPdf: () => {
      const recent = data?.recentSubmissions || [];
      return exportTablePdf(
        'TỔNG QUAN ĐIỀU HÀNH BIỂU MẪU & PHÊ DUYỆT ĐA CẤP',
        data ? `Biểu mẫu: ${data.totalForms} (${data.publishedForms} phát hành) · Hồ sơ: ${data.totalSubmissions} · Đã duyệt: ${data.approvedSubmissions} · TAT TB: ${data.avgTatHours}h` : 'Hồ sơ nộp gần nhất',
        ['Mã hồ sơ', 'Biểu mẫu', 'Người nộp', 'Bước', 'Giá trị', 'Trạng thái', 'Thời gian nộp'],
        recent.map((s) => [
          s.submissionCode, `${s.formCode} - ${s.formTitle}`, s.submitterName,
          `Cấp ${s.currentStepNo || 1}/${s.totalSteps || 1}`, s.normalizedAmountVnd ? fmtVnd(s.normalizedAmountVnd) : '—', s.status, fmtDate(s.submittedAt)
        ]),
        true,
        'tong-quan-dieu-hanh-miniform'
      );
    }
  }, [data]);

  if (loading) return <div className="card">Đang tải dữ liệu tổng quan điều hành...</div>;
  if (!data) return <div className="card">Chưa có dữ liệu.</div>;

  const slices = [
    { label: 'Chờ / Đang duyệt', value: data.pendingSubmissions, color: '#d97706' },
    { label: 'Đã phê duyệt', value: data.approvedSubmissions, color: '#059669' },
    { label: 'Từ chối', value: data.rejectedSubmissions, color: '#dc2626' }
  ];

  const slaIssues = (data.escalatedSubmissions || 0) + (data.breachedCount || 0);
  const workflowSteps = [
    {
      id: 'b1',
      stepNo: 1,
      phase: 'input',
      title: 'Danh mục Biểu mẫu & Từ điển Dữ liệu',
      subtitle: `${data.totalForms} biểu mẫu · ${pipeExtra.categoriesCount} nhóm · ${pipeExtra.lookupsCount} từ điển Lookup`,
      role: 'Quản trị',
      count: data.totalForms,
      countLabel: 'biểu mẫu',
      status: 'ok',
      to: '/forms'
    },
    {
      id: 'b2',
      stepNo: 2,
      phase: 'input',
      title: 'Thiết kế Form kéo-thả & Điều kiện Logic',
      subtitle: `${data.publishedForms} đang phát hành · ${data.draftForms} bản nháp & phiên bản`,
      role: 'Vận hành',
      count: data.publishedForms,
      countLabel: 'đang mở',
      status: 'ok',
      to: '/designer'
    },
    {
      id: 'b3',
      stepNo: 3,
      phase: 'process',
      title: 'Cấu hình Ma trận Thẩm quyền & SLA',
      subtitle: `${data.workflowsCount || 0} quy trình · ${pipeExtra.authorityCount} quy tắc thẩm quyền · ${pipeExtra.slaCount} SLA`,
      role: 'Quản trị',
      count: (data.workflowsCount || 0) + pipeExtra.authorityCount + pipeExtra.slaCount,
      countLabel: 'quy tắc/SLA',
      status: 'ok',
      to: '/masters/authority-matrix'
    },
    {
      id: 'b4',
      stepNo: 4,
      phase: 'process',
      title: 'Khởi tạo & Nộp Phiếu Yêu cầu',
      subtitle: `${data.totalSubmissions} hồ sơ đã nộp · ${data.issuedCount} số ấn chỉ đã cấp`,
      role: 'Nhân viên',
      count: data.totalSubmissions,
      countLabel: 'hồ sơ',
      status: 'ok',
      to: '/public-runner'
    },
    {
      id: 'b5',
      stepNo: 5,
      phase: 'approve',
      title: 'Phê duyệt Đa tầng / Song song / Trả sửa',
      subtitle: `${data.pendingSubmissions} hồ sơ chờ duyệt · ${data.returnedSubmissions || 0} trả sửa bổ sung`,
      role: 'Người duyệt',
      count: data.pendingSubmissions,
      pendingCount: data.pendingSubmissions,
      countLabel: 'chờ duyệt',
      status: data.pendingSubmissions > 0 ? 'warn' : 'ok',
      to: '/inbox',
      passLabel: 'Duyệt xong → Báo cáo TAT',
      passRoute: '/reports',
      failLabel: 'Trả sửa / Từ chối → Tra cứu HS',
      failRoute: '/submissions'
    },
    {
      id: 'b6',
      stepNo: 6,
      phase: 'finance',
      title: 'Tự động Leo thang SLA & Ghi nhận Kết quả',
      subtitle: `${data.escalatedSubmissions || 0} leo thang · ${data.breachedCount || 0} quá hạn (${data.slaBreachRate}%)`,
      role: 'Quản lý',
      count: slaIssues,
      pendingCount: data.breachedCount || 0,
      countLabel: 'SLA/leo thang',
      status: (data.breachedCount || 0) > 0 ? 'danger' : 'ok',
      to: '/submissions',
      passLabel: 'Đạt SLA → Báo cáo TAT',
      passRoute: '/reports',
      failLabel: 'Quá hạn SLA → Chính sách SLA',
      failRoute: '/masters/sla-policies'
    },
    {
      id: 'b7',
      stepNo: 7,
      phase: 'done',
      title: 'Báo cáo TAT, Điểm nghẽn & Ngân sách',
      subtitle: `${data.approvedSubmissions} hồ sơ hoàn tất · TAT TB ${data.avgTatHours} giờ`,
      role: 'Lãnh đạo',
      count: data.approvedSubmissions,
      countLabel: 'hoàn tất',
      status: 'ok',
      to: '/reports'
    }
  ];

  return (
    <div>
      <VinaWorkflowMap
        title="Luồng Biểu mẫu Động & Phê duyệt Đa tầng (7 Bước Đầu – Cuối)"
        subtitle="Từ Danh mục Biểu mẫu & Form Designer → Ma trận Thẩm quyền & SLA → Nộp Phiếu → Phê duyệt Đa tầng → Leo thang SLA & Báo cáo TAT."
        steps={workflowSteps}
        activeStepId={(data.breachedCount || 0) > 0 ? 'b6' : data.pendingSubmissions > 0 ? 'b5' : 'b4'}
        onSelectStep={(step) => {
          const target = step?.route || step?.to;
          if (target) navigate(target);
        }}
      />
      <div className="kpi-grid">
        <div className="kpi">
          <div className="kpi-top">
            <span className="kpi-label">Biểu mẫu Động</span>
            <div className="kpi-icon"><FileText size={16} /></div>
          </div>
          <div className="kpi-val">{data.totalForms}</div>
          <div className="kpi-sub"><span>{data.publishedForms} đang phát hành</span><span>{data.draftForms} nháp</span></div>
        </div>

        <div className="kpi">
          <div className="kpi-top">
            <span className="kpi-label">Hồ sơ đang xử lý</span>
            <div className="kpi-icon" style={{ background: 'var(--warn-bg)', color: 'var(--warn)', borderColor: 'var(--warn-border)' }}><Clock size={16} /></div>
          </div>
          <div className="kpi-val">{data.pendingSubmissions}</div>
          <div className="kpi-sub"><span>Tổng {data.totalSubmissions} hồ sơ</span><span>{data.returnedSubmissions || 0} trả sửa</span></div>
        </div>

        <div className="kpi">
          <div className="kpi-top">
            <span className="kpi-label">Đã phê duyệt</span>
            <div className="kpi-icon" style={{ background: 'var(--ok-bg)', color: 'var(--ok)', borderColor: 'var(--ok-border)' }}><CheckCircle2 size={16} /></div>
          </div>
          <div className="kpi-val">{data.approvedSubmissions}</div>
          <div className="kpi-sub"><span>TAT TB: <strong>{data.avgTatHours}h</strong></span><span>{data.workflowsCount || 0} quy trình</span></div>
        </div>

        <div className="kpi">
          <div className="kpi-top">
            <span className="kpi-label">Cảnh báo Trễ SLA</span>
            <div className="kpi-icon" style={{ background: 'var(--err-bg)', color: 'var(--err)', borderColor: 'var(--err-border)' }}><AlertTriangle size={16} /></div>
          </div>
          <div className="kpi-val">{data.slaBreachRate}%</div>
          <div className="kpi-sub"><span>{data.breachedCount || 0} hồ sơ quá hạn</span><span>{data.escalatedSubmissions || 0} leo thang</span></div>
        </div>

        <div className="kpi">
          <div className="kpi-top">
            <span className="kpi-label">Phôi &amp; Ấn chỉ</span>
            <div className="kpi-icon"><Ticket size={16} /></div>
          </div>
          <div className="kpi-val">{data.templatesCount}</div>
          <div className="kpi-sub"><span>{data.issuedCount} số đã cấp</span><Layers size={13} /></div>
        </div>
      </div>

      <div className="charts-grid">
        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">Sản lượng Hồ sơ theo Biểu mẫu (Top 10)</h2>
              <div className="muted">Biểu đồ thanh ngang chống chồng chữ trên toàn bộ 16+ biểu mẫu</div>
            </div>
            <button type="button" className="btn ghost sm" onClick={() => navigate('/reports')}>
              Xem BI đầy đủ <ArrowRight size={14} />
            </button>
          </div>
          <HorizontalBarChart items={data.byForm || []} valueKey="count" labelKey="formCode" subKey="title" maxItems={10} />
        </div>

        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">Tỷ trọng Trạng thái Hồ sơ</h2>
              <div className="muted">Phân bổ luồng xử lý toàn tổ chức</div>
            </div>
          </div>
          <StatusDonutChart slices={slices} centerLabel="Hồ sơ" />
          <div style={{ marginTop: 16, padding: '10px 12px', background: 'var(--surface-subtle)', borderRadius: 10, border: '1px solid var(--border)', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <div>
              <div style={{ fontWeight: 700, fontSize: 13 }}>Hộp thư Cần tôi duyệt</div>
              <div className="muted">Xử lý đa cấp, trả bổ sung hoặc thu hồi</div>
            </div>
            <button type="button" className="btn sm" onClick={() => navigate('/inbox')}>Mở hộp thư</button>
          </div>
        </div>
      </div>

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-header">
          <div>
            <h2 className="card-title">Hồ sơ Nộp Gần nhất</h2>
            <div className="muted">Nhấn vào hồ sơ để xem chi tiết đa cấp, lộ trình SLA và in phiếu PDF</div>
          </div>
          <button type="button" className="btn ghost sm" onClick={() => navigate('/submissions')}>Tất cả hồ sơ</button>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Mã hồ sơ</th>
                <th>Biểu mẫu</th>
                <th>Người nộp</th>
                <th>Bước</th>
                <th>Giá trị</th>
                <th>Trạng thái</th>
                <th>Hạn SLA</th>
                <th>Thời gian nộp</th>
              </tr>
            </thead>
            <tbody>
              {(data.recentSubmissions || []).map((s) => (
                <tr key={s.id} style={{ cursor: 'pointer' }} onClick={() => navigate(`/submissions?open=${s.id}`)}>
                  <td className="mono" style={{ fontWeight: 700, color: 'var(--brand)' }}>{s.submissionCode}</td>
                  <td>
                    <div className="mono" style={{ fontSize: 11.5, fontWeight: 700 }}>{s.formCode}</div>
                    <div className="muted" style={{ fontSize: 11.5 }}>{s.formTitle}</div>
                  </td>
                  <td>
                    <div style={{ fontWeight: 600 }}>{s.submitterName}</div>
                    <div className="muted" style={{ fontSize: 11.5 }}>{s.submitterEmail || 'Chưa có email'}</div>
                  </td>
                  <td className="mono">Cấp {s.currentStepNo || 1}/{s.totalSteps || 1}</td>
                  <td className="tnum">{s.normalizedAmountVnd ? fmtVnd(s.normalizedAmountVnd) : 'Không có số tiền'}</td>
                  <td><StatusBadge status={s.status} /></td>
                  <td><SlaPill dueAt={s.dueAt} status={s.status} /></td>
                  <td className="tnum muted">{fmtDate(s.submittedAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}
