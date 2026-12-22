import React from 'react';
import {
  Download,
  ArrowLeft,
  HardDrive,
  Cpu,
  ShieldCheck,
  FileText,
  HelpCircle,
  UserPlus,
} from 'lucide-react';
import { PATCH_NOTES } from '../data/hmmData';

export default function DownloadPage({ t, user, onBackHome, onOpenAuth }) {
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
            marginBottom: '36px',
            background:
              'radial-gradient(circle at 80% 20%, rgba(255, 78, 0, 0.16), transparent 55%), linear-gradient(145deg, #1a1d22 0%, #0d0f12 100%)',
          }}
        >
          <div className="hero-badge" style={{ marginBottom: '14px' }}>
            <Download size={15} />
            <span>{t.download.pageBadge}</span>
          </div>
          <h1 className="section-title" style={{ fontSize: 'clamp(2rem, 4vw, 3rem)' }}>
            {t.download.pageTitleA} <span>{t.download.pageTitleB}</span>
          </h1>
          <p className="section-subtitle" style={{ marginBottom: '26px' }}>
            {t.download.pageSubtitle}
          </p>

          <div className="grid-2">
            {/* Launcher Card: the installer the VPS serves at /downloads (server/deploy/empacotar-vps.ps1) */}
            <div className="metal-card" style={{ borderColor: 'var(--orange-primary)' }}>
              <div className="card-tag">
                <ShieldCheck size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                INSTALLER // .EXE
              </div>
              <h3>{t.download.launcherTitle}</h3>
              <p style={{ marginBottom: '16px' }}>{t.download.launcherMeta}</p>
              <a className="btn-hmm" href="/downloads/HmmReborn-Launcher-Setup.exe" download>
                <Download size={18} />
                <span>{t.download.downloadBtn}</span>
              </a>
            </div>

            {/* Game files ZIP: hosted on Google Drive */}
            <div className="metal-card">
              <div className="card-tag">
                <HardDrive size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                MIRROR // .ZIP
              </div>
              <h3>{t.download.mirrorZipTitle}</h3>
              <p style={{ marginBottom: '16px' }}>{t.download.mirrorZipMeta}</p>
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: '10px' }}>
                <a className="btn-hmm-outline" href="https://store.steampowered.com/" target="_blank" rel="noopener noreferrer">
                  <Download size={18} />
                  <span>{t.download.downloadZipBtn}</span>
                </a>
                {!user && (
                  <button
                    type="button"
                    className="btn-hmm"
                    onClick={() => onOpenAuth('register')}
                  >
                    <UserPlus size={18} />
                    <span>{t.download.createAccountCta}</span>
                  </button>
                )}
              </div>
            </div>
          </div>
        </div>

        {/* 3-Step Guide */}
        <div className="grid-3" style={{ marginBottom: '36px' }}>
          {t.download.steps.map((step) => (
            <div key={step.tag} className="metal-card">
              <div className="card-tag">{step.tag}</div>
              <h3>{step.title}</h3>
              <p>{step.desc}</p>
            </div>
          ))}
        </div>

        {/* Specs Table + Patch Notes */}
        <div className="grid-2" style={{ marginBottom: '36px' }}>
          <div className="metal-card">
            <div className="card-tag">
              <Cpu size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              {t.download.reqTag}
            </div>
            <h3 style={{ marginBottom: '16px' }}>{t.download.specsTitle}</h3>
            <div className="table-wrap">
              <table className="hmm-table">
                <thead>
                  <tr>
                    <th>{t.download.specCol}</th>
                    <th>{t.download.minCol}</th>
                    <th>{t.download.recCol}</th>
                  </tr>
                </thead>
                <tbody>
                  {t.download.specsRows.map((row) => (
                    <tr key={row[0]}>
                      <td style={{ fontWeight: 700, color: '#fff' }}>{row[0]}</td>
                      <td>{row[1]}</td>
                      <td style={{ color: '#86efac' }}>{row[2]}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <div className="metal-card">
            <div className="card-tag">
              <FileText size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              {t.download.patchTag}
            </div>
            <h3>{t.download.patchTitle}</h3>
            <div style={{ display: 'flex', flexDirection: 'column', gap: '16px', marginTop: '14px' }}>
              {PATCH_NOTES.map((patch) => (
                <div
                  key={patch.version}
                  style={{
                    borderLeft: '2px solid var(--orange-primary)',
                    paddingLeft: '14px',
                  }}
                >
                  <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '6px' }}>
                    <strong style={{ color: '#fff', fontSize: '0.92rem' }}>{patch.version}</strong>
                    <span style={{ fontSize: '0.78rem', color: 'var(--text-muted)' }}>{patch.date}</span>
                  </div>
                  <ul
                    style={{
                      paddingLeft: '16px',
                      fontSize: '0.83rem',
                      color: 'var(--text-muted)',
                      display: 'flex',
                      flexDirection: 'column',
                      gap: '4px',
                    }}
                  >
                    {patch.highlights.map((h) => (
                      <li key={h}>{h}</li>
                    ))}
                  </ul>
                </div>
              ))}
            </div>
          </div>
        </div>

        {/* FAQ */}
        <div className="metal-card">
          <div className="card-tag">
            <HelpCircle size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
            SUPORTE // FAQ
          </div>
          <h3 style={{ marginBottom: '18px' }}>{t.download.faqTitle}</h3>
          <div className="grid-3">
            {t.download.faqs.map((item) => (
              <div
                key={item.q}
                style={{
                  background: 'var(--bg-panel)',
                  border: '1px solid var(--border-metal)',
                  padding: '16px',
                }}
              >
                <h4 style={{ fontSize: '0.9rem', color: '#fff', marginBottom: '8px' }}>
                  {item.q}
                </h4>
                <p style={{ fontSize: '0.84rem', color: 'var(--text-muted)' }}>{item.a}</p>
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}
