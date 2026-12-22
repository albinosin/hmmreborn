import React, { useState } from 'react';
import {
  ArrowLeft,
  Gift,
  ExternalLink,
  CheckCircle2,
  Sparkles,
  ShieldCheck,
  CreditCard,
} from 'lucide-react';

export default function DonatePage({ t, user, onBackHome, onOpenAuth }) {
  const d = t.donate;
  const [selectedTier, setSelectedTier] = useState(d.packages[1]?.id || d.packages[0]?.id);
  const [nick, setNick] = useState(user?.nick || '');
  const [giftCode, setGiftCode] = useState('');
  const [status, setStatus] = useState(null); // { type: 'ok' | 'err', msg: string }

  const handleSelectRedeem = (pkgId) => {
    setSelectedTier(pkgId);
    setStatus(null);
    const el = document.getElementById('g2a-redeem-form');
    if (el) el.scrollIntoView({ behavior: 'smooth', block: 'center' });
  };

  const handleSubmit = (e) => {
    e.preventDefault();
    const activeNick = (user?.nick || nick).trim();
    if (!activeNick) {
      setStatus({ type: 'err', msg: d.redeemErrorNick });
      return;
    }
    if (giftCode.trim().length < 6) {
      setStatus({ type: 'err', msg: d.redeemErrorCode });
      return;
    }
    setStatus({ type: 'ok', msg: d.redeemSuccess });
    setGiftCode('');
  };

  return (
    <div style={{ paddingTop: '100px', paddingBottom: '80px' }}>
      <div className="container">
        <button
          type="button"
          className="btn-hmm-outline btn-sm"
          onClick={onBackHome}
          style={{ marginBottom: '24px' }}
        >
          <ArrowLeft size={16} />
          <span>{t.download.backHome}</span>
        </button>

        {/* Page Hero */}
        <div
          className="hero-arena-box"
          style={{
            padding: '36px 32px',
            marginBottom: '42px',
            background:
              'radial-gradient(circle at 82% 20%, rgba(255, 78, 0, 0.2), transparent 55%), linear-gradient(145deg, #1a1d22 0%, #0d0f12 100%)',
          }}
        >
          <div className="hero-badge" style={{ marginBottom: '14px' }}>
            <Gift size={15} />
            <span>{d.pageBadge}</span>
          </div>
          <h1 className="section-title" style={{ fontSize: 'clamp(2rem, 4vw, 3rem)' }}>
            {d.pageTitleA} <span>{d.pageTitleB}</span>
          </h1>
          <p className="section-subtitle" style={{ marginBottom: 0 }}>
            {d.pageSubtitle}
          </p>
        </div>

        {/* G2A Gift Cards Section */}
        <div style={{ marginBottom: '56px' }}>
          <div style={{ marginBottom: '24px' }}>
            <h2 className="section-title" style={{ fontSize: 'clamp(1.6rem, 3vw, 2.2rem)' }}>
              {d.cardsTitleA} <span>{d.cardsTitleB}</span>
            </h2>
            <p className="section-subtitle" style={{ marginBottom: 0 }}>
              {d.cardsSubtitle}
            </p>
          </div>

          <div className="grid-2" style={{ gap: '24px' }}>
            {d.packages.map((pkg) => (
              <div
                key={pkg.id}
                className="metal-card"
                style={{
                  borderColor: pkg.popular ? 'var(--orange-primary)' : undefined,
                  display: 'flex',
                  flexDirection: 'column',
                  justifyContent: 'space-between',
                  gap: '18px',
                }}
              >
                <div>
                  {/* Visual G2A Gift Card Header */}
                  <div
                    style={{
                      position: 'relative',
                      borderRadius: '6px',
                      padding: '20px 22px',
                      marginBottom: '18px',
                      background: pkg.popular
                        ? 'linear-gradient(135deg, #1b110d 0%, #2a1408 55%, #121418 100%)'
                        : 'linear-gradient(135deg, #16191e 0%, #101216 100%)',
                      border: pkg.popular
                        ? '1px solid rgba(255, 115, 29, 0.55)'
                        : '1px solid rgba(255, 255, 255, 0.1)',
                      overflow: 'hidden',
                    }}
                  >
                    <div
                      style={{
                        display: 'flex',
                        alignItems: 'center',
                        justifyContent: 'space-between',
                        gap: '10px',
                        marginBottom: '14px',
                      }}
                    >
                      <div style={{ display: 'inline-flex', alignItems: 'center', gap: '8px' }}>
                        <span
                          style={{
                            fontFamily: 'var(--font-display)',
                            fontWeight: 900,
                            fontSize: '0.9rem',
                            letterSpacing: '0.05em',
                            padding: '4px 10px',
                            background: '#0070ba',
                            color: '#fff',
                            borderRadius: '3px',
                          }}
                        >
                          PayPal
                        </span>
                        <span
                          style={{
                            fontFamily: 'var(--font-display)',
                            fontWeight: 900,
                            fontSize: '0.75rem',
                            letterSpacing: '0.06em',
                            padding: '3px 7px',
                            background: '#f05a28',
                            color: '#fff',
                            borderRadius: '3px',
                          }}
                        >
                          G2A
                        </span>
                        <span
                          style={{
                            fontFamily: 'var(--font-display)',
                            fontSize: '0.78rem',
                            letterSpacing: '0.1em',
                            color: '#d4d8df',
                          }}
                        >
                          GIFT CARD
                        </span>
                      </div>

                      {pkg.popular ? (
                        <span
                          style={{
                            fontFamily: 'var(--font-display)',
                            fontSize: '0.7rem',
                            letterSpacing: '0.08em',
                            padding: '3px 8px',
                            background: 'rgba(255, 115, 29, 0.2)',
                            border: '1px solid var(--orange-primary)',
                            color: 'var(--orange-bright)',
                            borderRadius: '3px',
                          }}
                        >
                          {d.popularBadge}
                        </span>
                      ) : (
                        <CreditCard size={18} color="var(--text-muted)" />
                      )}
                    </div>

                    <div
                      style={{
                        display: 'flex',
                        alignItems: 'baseline',
                        justifyContent: 'space-between',
                        flexWrap: 'wrap',
                        gap: '8px',
                      }}
                    >
                      <span
                        style={{
                          fontFamily: 'var(--font-display)',
                          fontSize: '2rem',
                          color: '#fff',
                          lineHeight: 1,
                        }}
                      >
                        {pkg.price}
                      </span>
                      <span
                        style={{
                          fontFamily: 'var(--font-display)',
                          fontSize: '1.1rem',
                          color: 'var(--orange-bright)',
                        }}
                      >
                        {pkg.cash}
                      </span>
                    </div>

                    <div
                      style={{
                        marginTop: '10px',
                        fontSize: '0.72rem',
                        letterSpacing: '0.08em',
                        color: 'var(--text-muted)',
                        textTransform: 'uppercase',
                      }}
                    >
                      {d.regionLabel} • {pkg.bonus}
                    </div>
                  </div>

                  <h3 style={{ marginBottom: '10px' }}>{pkg.name}</h3>
                  <ul
                    style={{
                      listStyle: 'none',
                      padding: 0,
                      margin: 0,
                      display: 'flex',
                      flexDirection: 'column',
                      gap: '8px',
                    }}
                  >
                    {pkg.perks.map((perk) => (
                      <li
                        key={perk}
                        style={{
                          display: 'flex',
                          alignItems: 'center',
                          gap: '8px',
                          color: 'var(--text-main)',
                          fontSize: '0.92rem',
                        }}
                      >
                        <CheckCircle2 size={15} color="var(--orange-bright)" style={{ flexShrink: 0 }} />
                        <span>{perk}</span>
                      </li>
                    ))}
                  </ul>
                </div>

                <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', paddingTop: '6px' }}>
                  <a
                    href={pkg.url}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="btn-hmm"
                    style={{ flex: 1, justifyContent: 'center' }}
                  >
                    <ExternalLink size={16} />
                    <span>{d.buyBtn}</span>
                  </a>
                  <button
                    type="button"
                    className="btn-hmm-outline"
                    onClick={() => handleSelectRedeem(pkg.id)}
                  >
                    <Sparkles size={16} />
                    <span>{d.redeemBtn}</span>
                  </button>
                </div>
              </div>
            ))}
          </div>
        </div>

        {/* How it works */}
        <div style={{ marginBottom: '56px' }}>
          <h2 className="section-title" style={{ fontSize: 'clamp(1.6rem, 3vw, 2.2rem)', marginBottom: '22px' }}>
            {d.howTitleA} <span>{d.howTitleB}</span>
          </h2>
          <div className="grid-3">
            {d.steps.map((step) => (
              <div key={step.tag} className="metal-card">
                <div className="card-tag">{step.tag}</div>
                <h3>{step.title}</h3>
                <p>{step.desc}</p>
              </div>
            ))}
          </div>
        </div>

        {/* Redeem G2A Gift Card Form */}
        <div
          id="g2a-redeem-form"
          className="metal-card"
          style={{
            borderColor: 'var(--orange-primary)',
            padding: '28px',
          }}
        >
          <div className="card-tag" style={{ marginBottom: '10px' }}>
            <ShieldCheck size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
            PAYPAL GIFT CARD // G2A REDEEM
          </div>
          <h2 className="section-title" style={{ fontSize: 'clamp(1.4rem, 2.6vw, 1.9rem)', marginBottom: '8px' }}>
            {d.redeemTitleA} <span>{d.redeemTitleB}</span>
          </h2>
          <p style={{ marginBottom: '22px' }}>{d.redeemDesc}</p>

          <form
            onSubmit={handleSubmit}
            style={{
              display: 'grid',
              gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))',
              gap: '16px',
              alignItems: 'end',
            }}
          >
            <div>
              <label
                style={{
                  display: 'block',
                  fontSize: '0.8rem',
                  fontFamily: 'var(--font-display)',
                  color: 'var(--text-muted)',
                  marginBottom: '6px',
                }}
              >
                {d.tierLabel}
              </label>
              <select
                value={selectedTier}
                onChange={(e) => setSelectedTier(e.target.value)}
                style={{
                  width: '100%',
                  padding: '11px 12px',
                  background: '#0b0d10',
                  border: '1px solid var(--border-metal)',
                  color: '#fff',
                  fontSize: '0.92rem',
                }}
              >
                {d.packages.map((pkg) => (
                  <option key={pkg.id} value={pkg.id}>
                    {pkg.name} ({pkg.cash})
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label
                style={{
                  display: 'block',
                  fontSize: '0.8rem',
                  fontFamily: 'var(--font-display)',
                  color: 'var(--text-muted)',
                  marginBottom: '6px',
                }}
              >
                {d.nickLabel}
              </label>
              <input
                type="text"
                value={user?.nick ?? nick}
                readOnly={Boolean(user?.nick)}
                onChange={(e) => setNick(e.target.value)}
                placeholder={d.nickPlaceholder}
                style={{
                  width: '100%',
                  padding: '11px 12px',
                  background: '#0b0d10',
                  border: '1px solid var(--border-metal)',
                  color: '#fff',
                  fontSize: '0.92rem',
                }}
              />
            </div>

            <div>
              <label
                style={{
                  display: 'block',
                  fontSize: '0.8rem',
                  fontFamily: 'var(--font-display)',
                  color: 'var(--text-muted)',
                  marginBottom: '6px',
                }}
              >
                {d.codeLabel}
              </label>
              <input
                type="text"
                value={giftCode}
                onChange={(e) => setGiftCode(e.target.value)}
                placeholder={d.codePlaceholder}
                style={{
                  width: '100%',
                  padding: '11px 12px',
                  background: '#0b0d10',
                  border: '1px solid var(--border-metal)',
                  color: '#fff',
                  fontFamily: 'monospace',
                  fontSize: '0.92rem',
                }}
              />
            </div>

            <div>
              {user ? (
                <button type="submit" className="btn-hmm" style={{ width: '100%', justifyContent: 'center' }}>
                  <Gift size={17} />
                  <span>{d.submitRedeem}</span>
                </button>
              ) : (
                <button
                  type="button"
                  className="btn-hmm"
                  style={{ width: '100%', justifyContent: 'center' }}
                  onClick={() => onOpenAuth('login')}
                >
                  <ShieldCheck size={17} />
                  <span>{d.loginRequiredBtn}</span>
                </button>
              )}
            </div>
          </form>

          {status && (
            <div
              style={{
                marginTop: '16px',
                padding: '12px 14px',
                border:
                  status.type === 'ok'
                    ? '1px solid rgba(56, 211, 153, 0.45)'
                    : '1px solid rgba(255, 82, 82, 0.45)',
                background:
                  status.type === 'ok' ? 'rgba(56, 211, 153, 0.1)' : 'rgba(255, 82, 82, 0.1)',
                color: status.type === 'ok' ? '#8bf2c8' : '#ff9a9a',
                fontSize: '0.92rem',
              }}
            >
              {status.msg}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
