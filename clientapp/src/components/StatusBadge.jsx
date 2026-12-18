import React from 'react';

const STATUS_META = {
  Published: { cls: 'ok', label: 'Đang phát hành' },
  Approved: { cls: 'ok', label: 'Đã phê duyệt' },
  Active: { cls: 'ok', label: 'Hoạt động' },
  Used: { cls: 'info', label: 'Đã cấp' },
  Submitted: { cls: 'info', label: 'Đã tiếp nhận' },
  Pending: { cls: 'warn', label: 'Chờ duyệt' },
  Level1Review: { cls: 'warn', label: 'Duyệt Cấp 1' },
  Level2Review: { cls: 'warn', label: 'Duyệt Cấp 2' },
  Level3Review: { cls: 'warn', label: 'Duyệt Cấp 3' },
  ReturnedForRevision: { cls: 'warn', label: 'Trả bổ sung' },
  Returned: { cls: 'warn', label: 'Trả bổ sung' },
  Escalated: { cls: 'err', label: 'Leo thang SLA' },
  Rejected: { cls: 'err', label: 'Từ chối' },
  Cancelled: { cls: 'err', label: 'Đã hủy' },
  Voided: { cls: 'err', label: 'Thu hồi (Void)' },
  Suspended: { cls: 'warn', label: 'Tạm ngưng' },
  Closed: { cls: 'gray', label: 'Đã đóng' },
  Archived: { cls: 'gray', label: 'Lưu trữ' },
  Draft: { cls: 'gray', label: 'Bản nháp' },
  Waiting: { cls: 'gray', label: 'Chờ bước trước' },
  Withdrawn: { cls: 'gray', label: 'Đã rút' },
  Scheduled: { cls: 'info', label: 'Lên lịch' },
  Expired: { cls: 'gray', label: 'Hết hạn' },
  Revoked: { cls: 'err', label: 'Đã thu hồi' }
};

export function StatusBadge({ status }) {
  const m = STATUS_META[status] || { cls: 'gray', label: status || '—' };
  return <span className={`badge ${m.cls}`}>{m.label}</span>;
}

export function SlaPill({ dueAt, status }) {
  if (!dueAt || ['Approved', 'Rejected', 'Voided', 'Withdrawn', 'Draft'].includes(status)) {
    return <span className="muted">—</span>;
  }
  const diffMs = new Date(dueAt).getTime() - Date.now();
  const hours = Math.round(diffMs / 3600000);
  if (diffMs < 0) {
    return <span className="badge err">Quá hạn {Math.abs(hours)}h</span>;
  }
  if (hours <= 4) {
    return <span className="badge warn">Còn {Math.max(1, hours)}h</span>;
  }
  return <span className="badge info">Còn {hours}h</span>;
}
