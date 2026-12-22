import React, { useEffect, useState } from 'react';
import { UserPlus, LogIn, ShieldCheck, Gamepad2, X } from 'lucide-react';
import { MACHINES } from '../data/hmmData';

export default function AuthModal({
  isOpen,
  initialMode,
  user,
  t,
  onClose,
  onRegister,
  onLogin,
  onLogout,
  onChangeMachine,
}) {
  const [mode, setMode] = useState(initialMode || 'register');
  const [form, setForm] = useState({
    nick: '',
    email: '',
    password: '',
    confirmPassword: '',
    region: 'SA',
    role: 'Interceptador',
    machine: 'Killer J',
    acceptRules: true,
  });
  const [loginForm, setLoginForm] = useState({ identifier: '', password: '' });
  const [feedback, setFeedback] = useState(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (isOpen) {
      setMode(initialMode === 'login' ? 'login' : 'register');
      setFeedback(null);
    }
  }, [isOpen, initialMode]);

  if (!isOpen) return null;

  const handleRegisterSubmit = async (e) => {
    e.preventDefault();
    setFeedback(null);
    if (form.password !== form.confirmPassword) {
      setFeedback({ type: 'error', text: t.auth.errMismatch });
      return;
    }
    if (!form.acceptRules) {
      setFeedback({ type: 'error', text: t.auth.errRules });
      return;
    }
    setBusy(true);
    try {
      await onRegister(form);
      setFeedback({ type: 'success', text: t.auth.okRegister });
    } catch (err) {
      setFeedback({ type: 'error', text: err.message });
    } finally {
      setBusy(false);
    }
  };

  const handleLoginSubmit = async (e) => {
    e.preventDefault();
    setFeedback(null);
    setBusy(true);
    try {
      await onLogin(loginForm);
      setFeedback({ type: 'success', text: t.auth.okLogin });
    } catch (err) {
      setFeedback({ type: 'error', text: err.message });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div
        className="modal-content"
        style={{ maxWidth: '640px' }}
        onClick={(e) => e.stopPropagation()}
      >
        <button
          type="button"
          onClick={onClose}
          aria-label="Fechar janela"
          style={{
            position: 'absolute',
            right: '16px',
            top: '16px',
            background: 'none',
            border: 'none',
            color: 'var(--text-muted)',
            cursor: 'pointer',
          }}
        >
          <X size={22} />
        </button>

        {user ? (
          <div>
            <div
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                gap: '6px',
                color: '#4ade80',
                fontSize: '0.8rem',
                fontWeight: 700,
                marginBottom: '6px',
              }}
            >
              <ShieldCheck size={16} /> {t.auth.activeAccount} // {user.region}
            </div>
            <h3 style={{ fontSize: '1.6rem', color: '#fff' }}>{user.nick}</h3>
            <p style={{ color: 'var(--text-muted)', fontSize: '0.86rem', marginBottom: '18px' }}>
              {user.email ? `${user.email} • ` : ''}
              <strong style={{ color: 'var(--orange-bright)' }}>
                {t.auth.level} {user.level}
              </strong>
            </p>

            <div className="stats-grid" style={{ marginBottom: '18px' }}>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.auth.matches}</div>
                <div className="telemetry-value">{user.matches}</div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.auth.losses}</div>
                <div className="telemetry-value">{user.losses}</div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.auth.machine}</div>
                <div className="telemetry-value" style={{ fontSize: '1.05rem' }}>
                  {user.machine}
                </div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.auth.wins}</div>
                <div className="telemetry-value">{user.wins}</div>
              </div>
            </div>

            <div className="metal-card" style={{ padding: '16px', marginBottom: '14px' }}>
              <div className="card-tag">
                <Gamepad2 size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                {t.auth.howToPlayTitle}
              </div>
              <p style={{ fontSize: '0.88rem' }}>{t.auth.howToPlay}</p>
            </div>

            <div className="metal-card" style={{ padding: '16px', marginBottom: '18px' }}>
              <div className="card-tag">{t.auth.changeMachine}</div>
              <select
                className="input-hmm"
                style={{ width: '100%' }}
                value={user.machine}
                onChange={(e) => onChangeMachine(e.target.value)}
              >
                {MACHINES.map((m) => (
                  <option key={m.id} value={m.name}>
                    {m.name} ({m.role})
                  </option>
                ))}
              </select>
            </div>

            <button
              type="button"
              className="btn-hmm-outline btn-sm"
              onClick={() => {
                onLogout();
                onClose();
              }}
            >
              {t.auth.logout}
            </button>
          </div>
        ) : (
          <div>
            <h3 style={{ fontSize: '1.5rem', color: '#fff', marginBottom: '14px' }}>
              {mode === 'register' ? t.auth.titleRegister : t.auth.titleLogin}
            </h3>

            <div style={{ display: 'flex', gap: '10px', marginBottom: '20px' }}>
              <button
                type="button"
                className={`filter-btn ${mode === 'register' ? 'active' : ''}`}
                onClick={() => {
                  setMode('register');
                  setFeedback(null);
                }}
              >
                <UserPlus size={14} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                {t.auth.tabRegister}
              </button>
              <button
                type="button"
                className={`filter-btn ${mode === 'login' ? 'active' : ''}`}
                onClick={() => {
                  setMode('login');
                  setFeedback(null);
                }}
              >
                <LogIn size={14} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                {t.auth.tabLogin}
              </button>
            </div>

            {feedback && (
              <div
                className={`alert-box ${
                  feedback.type === 'error' ? 'alert-error' : 'alert-success'
                }`}
              >
                {feedback.text}
              </div>
            )}

            {mode === 'register' ? (
              <form onSubmit={handleRegisterSubmit} className="form-grid">
                <div className="form-field">
                  <label htmlFor="modal-nick">Nickname no Jogo</label>
                  <input
                    id="modal-nick"
                    type="text"
                    required
                    placeholder="Ex: MetalSlayer_BR"
                    pattern="[A-Za-z0-9_]{3,16}"
                    maxLength={16}
                    title="3 a 16: letras, números ou _"
                    className="input-hmm"
                    value={form.nick}
                    onChange={(e) => setForm({ ...form, nick: e.target.value })}
                  />
                </div>
                <div className="form-field">
                  <label htmlFor="modal-email">E-mail</label>
                  <input
                    id="modal-email"
                    type="email"
                    required
                    placeholder="piloto@hmmreborn.online"
                    className="input-hmm"
                    value={form.email}
                    onChange={(e) => setForm({ ...form, email: e.target.value })}
                  />
                </div>
                <div className="form-field">
                  <label htmlFor="modal-pass">{t.auth.password}</label>
                  <input
                    id="modal-pass"
                    type="password"
                    required
                    minLength={8}
                    autoComplete="new-password"
                    placeholder="••••••••"
                    className="input-hmm"
                    value={form.password}
                    onChange={(e) => setForm({ ...form, password: e.target.value })}
                  />
                </div>
                <div className="form-field">
                  <label htmlFor="modal-confirm">Confirmar Senha</label>
                  <input
                    id="modal-confirm"
                    type="password"
                    required
                    placeholder="••••••••"
                    className="input-hmm"
                    value={form.confirmPassword}
                    onChange={(e) => setForm({ ...form, confirmPassword: e.target.value })}
                  />
                </div>
                <div className="form-field">
                  <label htmlFor="modal-region">Região Preferida</label>
                  <select
                    id="modal-region"
                    className="input-hmm"
                    value={form.region}
                    onChange={(e) => setForm({ ...form, region: e.target.value })}
                  >
                    <option value="SA">América do Sul (São Paulo)</option>
                    <option value="NA">América do Norte (Miami)</option>
                    <option value="EU">Europa (Frankfurt)</option>
                  </select>
                </div>
                <div className="form-field">
                  <label htmlFor="modal-role">Função Principal</label>
                  <select
                    id="modal-role"
                    className="input-hmm"
                    value={form.role}
                    onChange={(e) => setForm({ ...form, role: e.target.value })}
                  >
                    <option value="Interceptador">Interceptador</option>
                    <option value="Suporte">Suporte</option>
                    <option value="Transportador">Transportador</option>
                  </select>
                </div>
                <div className="form-field full">
                  <label
                    style={{
                      display: 'flex',
                      alignItems: 'center',
                      gap: '10px',
                      textTransform: 'none',
                      cursor: 'pointer',
                    }}
                  >
                    <input
                      type="checkbox"
                      checked={form.acceptRules}
                      onChange={(e) => setForm({ ...form, acceptRules: e.target.checked })}
                    />
                    <span>
                      Aceito as regras de conduta e anti-cheat do servidor privado HMM Reborn.
                    </span>
                  </label>
                </div>
                <div className="form-field full">
                  <button type="submit" className="btn-hmm" disabled={busy}>
                    <UserPlus size={18} />
                    <span>{busy ? '...' : t.auth.submitRegister}</span>
                  </button>
                </div>
              </form>
            ) : (
              <form onSubmit={handleLoginSubmit} className="form-grid">
                <div className="form-field full">
                  <label htmlFor="modal-login-id">Nickname ou E-mail</label>
                  <input
                    id="modal-login-id"
                    type="text"
                    required
                    placeholder="Seu nickname ou e-mail"
                    className="input-hmm"
                    value={loginForm.identifier}
                    onChange={(e) =>
                      setLoginForm({ ...loginForm, identifier: e.target.value })
                    }
                  />
                </div>
                <div className="form-field full">
                  <label htmlFor="modal-login-pass">Senha</label>
                  <input
                    id="modal-login-pass"
                    type="password"
                    required
                    placeholder="••••••••"
                    className="input-hmm"
                    value={loginForm.password}
                    onChange={(e) =>
                      setLoginForm({ ...loginForm, password: e.target.value })
                    }
                  />
                </div>
                <div className="form-field full">
                  <button type="submit" className="btn-hmm" disabled={busy}>
                    <LogIn size={18} />
                    <span>{busy ? '...' : t.auth.submitLogin}</span>
                  </button>
                </div>
              </form>
            )}
          </div>
        )}
      </div>
    </div>
  );
}
