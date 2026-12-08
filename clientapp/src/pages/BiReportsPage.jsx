import React, { useEffect, useState } from 'react';
import { FileSpreadsheet, Printer, Clock, AlertTriangle, CheckCircle2, Wallet } from 'lucide-react';
import { apiFetch, downloadFile, exportTableXlsx, fmtVnd } from '../api';
import { HorizontalBarChart, AgingBucketChart } from '../components/Charts';

export default function BiReportsPage({ notify }) {
  const [bi, setBi] = useState(null);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    apiFetch('/api/v1/reports/bi')
      .then(setBi)
      .catch((e) => notify?.(false, e.message))
      .finally(() => setLoading(false));
  }, []);

  if (loading) return <div className="card">Đang tổng hợp dữ liệu BI &amp; SLA...</div>;
  if (!bi) return <div className="card">Không có dữ liệu báo cáo.</div>;

  const { kpis, volumeByForm = [], agingBuckets = [], approverBottlenecks = [] } = bi;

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
          <div className="muted">Sản lượng theo biểu mẫu, Thời gian xử lý (TAT), Tỷ lệ vi phạm SLA &amp; Phân tích điểm nghẽn</div>
        </div>
        <div className="sp" />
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
    </div>
  );
}
