import React from 'react';

export function HorizontalBarChart({ items = [], valueKey = 'count', labelKey = 'formCode', subKey = 'title', color = '#4f46e5', maxItems = 10 }) {
  const rows = items.slice(0, maxItems);
  if (!rows.length) return <div className="muted">Chưa có dữ liệu biểu đồ.</div>;
  const maxVal = Math.max(1, ...rows.map((r) => Number(r[valueKey] || 0)));

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 9 }}>
      {rows.map((r, idx) => {
        const v = Number(r[valueKey] || 0);
        const pct = Math.max(3, Math.round((v / maxVal) * 100));
        return (
          <div key={idx} style={{ display: 'grid', gridTemplateColumns: '150px 1fr 48px', alignItems: 'center', gap: 10 }}>
            <div style={{ minWidth: 0 }}>
              <div className="mono" style={{ fontSize: 11.5, fontWeight: 700, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }} title={r[subKey] || r[labelKey]}>
                {r[labelKey]}
              </div>
              {r[subKey] && (
                <div className="muted" style={{ fontSize: 10.5, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }} title={r[subKey]}>
                  {r[subKey]}
                </div>
              )}
            </div>
            <div style={{ height: 14, background: '#f1f5f9', borderRadius: 999, overflow: 'hidden' }}>
              <div style={{ width: `${pct}%`, height: '100%', background: color, borderRadius: 999, transition: 'width .25s ease' }} />
            </div>
            <div className="tnum" style={{ textAlign: 'right', fontWeight: 800, fontSize: 12.5 }}>{v}</div>
          </div>
        );
      })}
    </div>
  );
}

export function StatusDonutChart({ slices = [], centerLabel = 'Hồ sơ' }) {
  const sum = slices.reduce((a, b) => a + (b.value || 0), 0);
  const total = sum || 1;
  const r = 56;
  const c = 2 * Math.PI * r;
  let off = 0;

  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 18, flexWrap: 'wrap' }}>
      <svg width="160" height="160" viewBox="0 0 160 160">
        <circle cx="80" cy="80" r={r} fill="none" stroke="#f1f5f9" strokeWidth="19" />
        {slices.map((s, idx) => {
          const frac = (s.value || 0) / total;
          const dash = `${frac * c} ${c}`;
          const offset = -off;
          off += frac * c;
          return (
            <circle
              key={idx}
              cx="80" cy="80" r={r}
              fill="none" stroke={s.color} strokeWidth="19"
              strokeDasharray={dash} strokeDashoffset={offset}
              transform="rotate(-90 80 80)"
            />
          );
        })}
        <text x="80" y="76" textAnchor="middle" fontSize="22" fontWeight="800" fill="#0f172a">{sum}</text>
        <text x="80" y="94" textAnchor="middle" fontSize="11" fill="#64748b">{centerLabel}</text>
      </svg>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 7, flex: 1, minWidth: 140 }}>
        {slices.map((s, idx) => (
          <div key={idx} style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', fontSize: 12.5 }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
              <span style={{ width: 9, height: 9, borderRadius: 3, background: s.color }} />
              {s.label}
            </span>
            <strong className="tnum">{s.value}</strong>
          </div>
        ))}
      </div>
    </div>
  );
}

export function AgingBucketChart({ buckets = [] }) {
  if (!buckets.length) return <div className="muted">Không có hồ sơ tồn đọng.</div>;
  const max = Math.max(1, ...buckets.map((b) => b.count));
  const colors = ['#059669', '#0284c7', '#d97706', '#dc2626'];
  return (
    <svg viewBox="0 0 420 185" style={{ width: '100%', height: 'auto', display: 'block' }}>
      {[0, 0.5, 1].map((t, i) => {
        const y = 20 + 120 * (1 - t);
        return (
          <g key={i}>
            <line x1="36" y1={y} x2="404" y2={y} stroke="#e2e8f0" strokeDasharray={t ? '3 3' : undefined} />
            <text x="30" y={y + 4} textAnchor="end" fontSize="10" fill="#64748b">{Math.round(max * t)}</text>
          </g>
        );
      })}
      {buckets.map((b, i) => {
        const step = 368 / buckets.length;
        const bw = 46;
        const bh = Math.max(4, (b.count / max) * 120);
        const x = 36 + i * step + (step - bw) / 2;
        const y = 20 + 120 - bh;
        return (
          <g key={i}>
            <rect x={x} y={y} width={bw} height={bh} rx="6" fill={colors[i % colors.length]} opacity="0.92" />
            <text x={x + bw / 2} y={y - 6} textAnchor="middle" fontSize="11.5" fontWeight="800" fill="#0f172a">{b.count}</text>
            <text x={x + bw / 2} y="162" textAnchor="middle" fontSize="11" fill="#475569" fontWeight="600">{b.bucket}</text>
          </g>
        );
      })}
    </svg>
  );
}
