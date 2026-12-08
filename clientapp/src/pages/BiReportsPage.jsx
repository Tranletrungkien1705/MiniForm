import React, { useEffect, useState } from 'react';
import { FileSpreadsheet, Printer, Clock, AlertTriangle, CheckCircle2, Wallet } from 'lucide-react';
import { apiFetch, downloadFile, exportTableXlsx, fmtVnd } from '../api';
import { HorizontalBarChart, AgingBucketChart } from '../components/Charts';

export default function BiReportsPage({ notify }) {
  const [bi, setBi] = useState(null);
  const [loading, setLoading] = useState(true);
  const [orgUnits, setOrgUnits] = useState([]);
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const [orgUnitId, setOrgUnitId] = useState('');

  const loadBi = () => {
    setLoading(true);
    const qs = new URLSearchParams();
    if (fromDate) qs.set('from', fromDate);
    if (toDate) qs.set('to', toDate);
    if (orgUnitId) qs.set('orgUnitId', orgUnitId);
    const s = qs.toString();
    apiFetch('/api/v1/reports/bi' + (s ? `?${s}` : ''))
      .then(setBi)
      .catch((e) => notify?.(false, e.message))
      .finally(() => setLoading(false));
  };

  useEffect(() => {
    apiFetch('/api/v1/masters/org-units?pageSize=100').then((r) => setOrgUnits(r.items || [])).catch(() => {});
  }, []);

  useEffect(() => {
    loadBi();
  }, [fromDate, toDate, orgUnitId]);

  if (loading && !bi) return <div className="card">Đang tổng hợp dữ liệu BI &amp; SLA...</div>;
  if (!bi) return <div className="card">Không có dữ liệu báo cáo.</div>;

  const {
    kpis, volumeByForm = [], agingBuckets = [], approverBottlenecks = [],
    slaByCategory = [], slaByWorkflow = [], rejectionPareto = [], bc26Reconciliation = null, webhookSummary = null
  } = bi;

  const exportBiXlsx = () => {
    exportTableXlsx(
      'Báo cáo Quản trị BI & Hiệu suất Phê duyệt SLA',
      'ApproverBottleneck',
      ['Người duyệt', 'Email', 'Đang chờ', 'Đã duyệt', 'Trả sửa', 'Từ chối', 'Quá hạn/Leo thang', 'TAT TB (giờ)', '% Trễ SLA'],
      approverBottlenecks.map((a) => [
        a.displayName, a.approverEmail, String(a.pendingQueue), String(a.approvedCount),
        String(a.returnedCount), String(a.rejectedCount), String(a.escalatedOrOverdue),
        String(a.avgStepTatHours), `${a.slaBreachPct}%`
      ])
    ).catch((e) => notify?.(false, e.message));
  };

  return (
    <div>
      <div className="toolbar">
        <div>
          <h1 style={{ margin: 0 }}>Báo cáo Quản trị BI, SLA &amp; Điểm nghẽn Phê duyệt</h1>
          <div className="muted">Sản lượng theo biểu mẫu, Thời gian xử lý (TAT), Pareto từ chối, BC26 phôi &amp; Phân tích điểm nghẽn</div>
        </div>
        <div className="sp" />
        <input type="date" value={fromDate} onChange={(e) => setFromDate(e.target.value)} aria-label="Từ ngày" />
        <input type="date" value={toDate} onChange={(e) => setToDate(e.target.value)} aria-label="Đến ngày" />
        <select value={orgUnitId} onChange={(e) => setOrgUnitId(e.target.value)}>
          <option value="">Tất cả phòng ban</option>
          {orgUnits.map((u) => <option key={u.id} value={u.id}>{u.unitName}</option>)}
        </select>
        <button type="button" className="btn ghost sm" onClick={exportBiXlsx}>
          <FileSpreadsheet size={15} /> Xuất Excel (.xlsx)
        </button>
        <button type="button" className="btn sm" onClick={() => downloadFile('/api/v1/export/bi.pdf', 'miniform-bi-sla.pdf').catch((e) => notify?.(false, e.message))}>
          <Printer size={15} /> In / Tải PDF
        </button>
      </div>

      <div className="kpi-grid">
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Approval TAT Trung bình</span><div className="kpi-icon"><Clock size={16} /></div></div>
          <div className="kpi-val">{kpis.avgEndToEndTatHours} giờ</div>
          <div className="kpi-sub"><span>Phản hồi đầu: {kpis.avgFirstResponseHours}h</span><span>FPY: {kpis.firstPassYieldPct}%</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Tỷ lệ Tuân thủ SLA</span><div className="kpi-icon" style={{ background: 'var(--ok-bg)', color: 'var(--ok)' }}><CheckCircle2 size={16} /></div></div>
          <div className="kpi-val">{kpis.slaComplianceRate}%</div>
          <div className="kpi-sub"><span>{kpis.totalSubmissions} tổng hồ sơ</span><span>{kpis.activeBacklog} đang tồn</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">SLA Breach Rate</span><div className="kpi-icon" style={{ background: 'var(--err-bg)', color: 'var(--err)' }}><AlertTriangle size={16} /></div></div>
          <div className="kpi-val">{kpis.slaBreachRate}%</div>
          <div className="kpi-sub"><span>{kpis.breachedActive} hồ sơ quá hạn</span><span>Cần xử lý ngay</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Giá trị Trình duyệt</span><div className="kpi-icon"><Wallet size={16} /></div></div>
          <div className="kpi-val" style={{ fontSize: 18 }}>{fmtVnd(kpis.totalRequestedVnd)}</div>
          <div className="kpi-sub"><span>Đã duyệt: {fmtVnd(kpis.approvedExposureVnd)}</span></div>
        </div>
      </div>

      <div className="charts-grid">
        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">1. Sản lượng Hồ sơ theo Biểu mẫu (Submission Volume)</h2>
              <div className="muted">Hiển thị ngang sạch sẽ 16 biểu mẫu — không chồng nhãn trục X</div>
            </div>
          </div>
          <HorizontalBarChart items={volumeByForm} valueKey="total" labelKey="formCode" subKey="title" maxItems={16} />
        </div>

        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">2. Phân bổ Tuổi Hồ sơ Tồn &amp; Cảnh báo SLA</h2>
              <div className="muted">Theo dõi nhóm hồ sơ tồn &lt;4h, 4–24h, 24–72h và &gt;72h</div>
            </div>
          </div>
          <AgingBucketChart buckets={agingBuckets} />
          <div style={{ marginTop: 14, padding: 10, borderRadius: 8, background: 'var(--surface-subtle)', border: '1px solid var(--border)', fontSize: 12.5 }}>
            <div><strong>Ngân sách Đang chờ duyệt:</strong> {fmtVnd(kpis.pendingExposureVnd)}</div>
            <div style={{ marginTop: 4 }}><strong>Tiết kiệm / Chặn rủi ro (Từ chối):</strong> {fmtVnd(kpis.rejectedSavingsVnd)}</div>
          </div>
        </div>
      </div>

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-header">
          <div>
            <h2 className="card-title">3. Phân tích Điểm nghẽn Người duyệt (Bottleneck Approver Analysis)</h2>
            <div className="muted">Xếp hạng người duyệt theo số lượng tồn đọng, hồ sơ quá hạn và TAT trung bình mỗi bước</div>
          </div>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Người duyệt</th>
                <th>Email</th>
                <th style={{ textAlign: 'right' }}>Đang chờ</th>
                <th style={{ textAlign: 'right' }}>Đã duyệt</th>
                <th style={{ textAlign: 'right' }}>Trả bổ sung</th>
                <th style={{ textAlign: 'right' }}>Từ chối</th>
                <th style={{ textAlign: 'right' }}>Quá hạn / Leo thang</th>
                <th style={{ textAlign: 'right' }}>TAT TB (giờ)</th>
                <th style={{ textAlign: 'right' }}>% Trễ SLA</th>
              </tr>
            </thead>
            <tbody>
              {approverBottlenecks.map((a) => (
                <tr key={a.approverEmail}>
                  <td style={{ fontWeight: 700 }}>{a.displayName}</td>
                  <td className="mono">{a.approverEmail}</td>
                  <td className="tnum" style={{ textAlign: 'right', fontWeight: 700 }}>{a.pendingQueue}</td>
                  <td className="tnum" style={{ textAlign: 'right', color: 'var(--ok)', fontWeight: 700 }}>{a.approvedCount}</td>
                  <td className="tnum" style={{ textAlign: 'right', color: 'var(--warn)' }}>{a.returnedCount}</td>
                  <td className="tnum" style={{ textAlign: 'right', color: 'var(--err)' }}>{a.rejectedCount}</td>
                  <td className="tnum" style={{ textAlign: 'right' }}>
                    {a.escalatedOrOverdue > 0 ? <span className="badge err">{a.escalatedOrOverdue}</span> : '0'}
                  </td>
                  <td className="tnum" style={{ textAlign: 'right' }}>{a.avgStepTatHours}h</td>
                  <td className="tnum" style={{ textAlign: 'right' }}>{a.slaBreachPct}%</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div className="charts-grid" style={{ marginTop: 16 }}>
        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">4. Hoàn thành SLA theo Danh mục &amp; Quy trình Phê duyệt</h2>
              <div className="muted">Đo lường tỷ lệ đúng hạn SLA và TAT trung bình từng luồng duyệt</div>
            </div>
          </div>
          <div className="table-wrap" style={{ marginBottom: 12 }}>
            <table>
              <thead><tr><th>Nhóm / Danh mục</th><th style={{ textAlign: 'right' }}>Tổng HS</th><th style={{ textAlign: 'right' }}>Đạt SLA</th><th style={{ textAlign: 'right' }}>TAT TB</th></tr></thead>
              <tbody>
                {slaByCategory.map((c) => (
                  <tr key={c.category}>
                    <td><strong>{c.category}</strong></td>
                    <td className="tnum" style={{ textAlign: 'right' }}>{c.total}</td>
                    <td className="tnum" style={{ textAlign: 'right', color: 'var(--ok)', fontWeight: 700 }}>{c.slaCompletionRate}%</td>
                    <td className="tnum" style={{ textAlign: 'right' }}>{c.avgTatHours}h</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="table-wrap">
            <table>
              <thead><tr><th>Quy trình Phê duyệt</th><th style={{ textAlign: 'right' }}>Tổng HS</th><th style={{ textAlign: 'right' }}>Đạt SLA</th><th style={{ textAlign: 'right' }}>TAT TB</th></tr></thead>
              <tbody>
                {slaByWorkflow.map((w) => (
                  <tr key={w.workflowId}>
                    <td><strong>{w.workflowName}</strong></td>
                    <td className="tnum" style={{ textAlign: 'right' }}>{w.total}</td>
                    <td className="tnum" style={{ textAlign: 'right', color: 'var(--brand)', fontWeight: 700 }}>{w.slaCompletionRate}%</td>
                    <td className="tnum" style={{ textAlign: 'right' }}>{w.avgTatHours}h</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
          <div className="card" style={{ marginBottom: 0 }}>
            <div className="card-header">
              <div>
                <h2 className="card-title">5. Pareto Nguyên nhân Từ chối / Trả bổ sung</h2>
                <div className="muted">Các nguyên nhân tắc nghẽn chất lượng hồ sơ thường gặp</div>
              </div>
            </div>
            {rejectionPareto.length === 0 ? (
              <div className="muted">Chưa ghi nhận hồ sơ bị trả sửa hoặc từ chối.</div>
            ) : (
              <HorizontalBarChart items={rejectionPareto} valueKey="count" labelKey="reason" subKey="pct" color="#dc2626" maxItems={8} />
            )}
          </div>

          {bc26Reconciliation && (
            <div className="card" style={{ marginBottom: 0 }}>
              <div className="card-header">
                <div>
                  <h2 className="card-title">6. Đối soát Tồn Phôi Ấn chỉ BC26 &amp; Webhook</h2>
                  <div className="muted">Tổng hợp cấp phát, hủy số tuần tự và sức khỏe Webhook</div>
                </div>
              </div>
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: 10, fontSize: 12.5 }}>
                <div><strong>Dải phôi hoạt động:</strong> {bc26Reconciliation.activeTemplates}/{bc26Reconciliation.totalTemplates}</div>
                <div><strong>Cảnh báo sắp cạn:</strong> <span style={{ color: bc26Reconciliation.lowStockCount > 0 ? 'var(--err)' : 'var(--ok)', fontWeight: 700 }}>{bc26Reconciliation.lowStockCount} dải</span></div>
                <div><strong>Số đã sử dụng:</strong> <span className="tnum">{bc26Reconciliation.totalUsed}</span></div>
                <div><strong>Số đã hủy:</strong> <span className="tnum" style={{ color: 'var(--err)' }}>{bc26Reconciliation.totalCancelled}</span></div>
                <div><strong>Tổng tồn còn lại:</strong> <strong className="tnum">{bc26Reconciliation.totalRemaining}</strong> ({bc26Reconciliation.usagePct}% đã dùng)</div>
                {webhookSummary && <div><strong>Webhook sống:</strong> {webhookSummary.activeEndpoints}/{webhookSummary.totalEndpoints} ({webhookSummary.avgSuccessRatePct}%)</div>}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
