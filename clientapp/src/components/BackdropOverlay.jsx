import React, { useEffect, useRef } from 'react';

export function ModalBackdrop({ onClose, className = 'modal-backdrop', role = 'dialog', ariaLabel, children }) {
  const downOnBackdrop = useRef(false);

  useEffect(() => {
    const onKey = (e) => {
      if (e.key === 'Escape') onClose?.();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  return (
    <div
      className={className}
      role={role}
      aria-modal="true"
      aria-label={ariaLabel}
      onMouseDown={(e) => {
        downOnBackdrop.current = e.target === e.currentTarget;
      }}
      onClick={(e) => {
        if (downOnBackdrop.current && e.target === e.currentTarget) onClose?.();
        downOnBackdrop.current = false;
      }}
    >
      {children}
    </div>
  );
}

export function DrawerBackdrop({ onClose, className = 'drawer-backdrop', children }) {
  const downOnBackdrop = useRef(false);

  useEffect(() => {
    const onKey = (e) => {
      if (e.key === 'Escape') onClose?.();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  return (
    <div
      className={className}
      role="presentation"
      onMouseDown={(e) => {
        downOnBackdrop.current = e.target === e.currentTarget;
      }}
      onClick={(e) => {
        if (downOnBackdrop.current && e.target === e.currentTarget) onClose?.();
        downOnBackdrop.current = false;
      }}
    >
      {children}
    </div>
  );
}
