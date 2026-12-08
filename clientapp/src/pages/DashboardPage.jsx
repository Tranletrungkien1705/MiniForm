import React, { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { FileText, Clock, CheckCircle2, AlertTriangle, Ticket, Layers, ArrowRight } from 'lucide-react';
import { apiFetch, fmtDate, fmtVnd } from '../api';
import { HorizontalBarChart, StatusDonutChart } from '../components/Charts';
import { StatusBadge, SlaPill } from '../components/StatusBadge';

export default function DashboardPage({ notify }) {
  const [data, setData] = useState(null);
  const [loading, setLoading] = useState(true);
  const navigate = useNavigate();

  useEffect(() => {
    let alive = true;
    apiFetch('/api/forms/dashboard')
      .then((res) => { if (alive) setData(res); })
      .catch((e) => { if (alive) notify?.(false, e.message); })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, []);

  if (loading) return <div className="card">Đang tải dữ liệu tổng quan điều hành...</div>;
  if (!data) return <div className="card">Chưa có dữ liệu.</div>;

  const slices = [
    { label: 'Chờ / Đang duyệt', value: data.pendingSubmissions, color: '#d97706' },
    { label: 'Đã phê duyệt', value: data.approvedSubmissions, color: '#059669' },
    { label: 'Từ chối', value: data.rejectedSubmissions, color: '#dc2626' }
  ];

  return (
    <div>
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
                    <div className="muted" style={{ fontSize: 11.5 }}>{s.submitterEmail || '—'}</div>
                  </td>
                  <td className="mono">Cấp {s.currentStepNo || 1}/{s.totalSteps || 1}</td>
                  <td className="tnum">{s.normalizedAmountVnd ? fmtVnd(s.normalizedAmountVnd) : '—'}</td>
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
