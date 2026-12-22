import React from 'react';
import { Download, Cpu, FileText, CheckCircle2 } from 'lucide-react';
import { PATCH_NOTES } from '../data/hmmData';

export default function DownloadAndPatchSection({ t }) {
  return (
    <section id="download" className="section">
      <div className="container">
        <div className="section-header">
          <div className="section-kicker">
            <Download size={15} />
            <span>{t.download.kicker}</span>
          </div>
          <h2 className="section-title">
            {t.download.titleA} <span>{t.download.titleB}</span>
          </h2>
          <p className="section-subtitle">{t.download.subtitle}</p>
        </div>

        <div className="grid-3" style={{ marginBottom: '36px' }}>
          {t.download.steps.map((step) => (
            <div key={step.tag} className="metal-card">
              <div className="card-tag">{step.tag}</div>
              <h3>{step.title}</h3>
              <p>{step.desc}</p>
            </div>
          ))}
        </div>

        <div className="grid-2">
          <div className="metal-card">
            <div className="card-tag">
              <Cpu size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              {t.download.reqTag}
            </div>
            <h3>HMM Reborn Launcher v1.4.2</h3>
            <p style={{ marginBottom: '16px' }}>{t.download.reqDesc}</p>
            <ul
              style={{
                listStyle: 'none',
                display: 'flex',
                flexDirection: 'column',
                gap: '8px',
                fontSize: '0.86rem',
                color: 'var(--text-muted)',
                marginBottom: '22px',
              }}
            >
              <li>
                <CheckCircle2 size={14} color="#4ade80" style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                CPU: Intel Core i3 / AMD Ryzen 3 ou superior
              </li>
              <li>
                <CheckCircle2 size={14} color="#4ade80" style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                RAM: 4 GB (8 GB recomendado)
              </li>
              <li>
                <CheckCircle2 size={14} color="#4ade80" style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                GPU: GTX 750 Ti / RX 550 ou superior (DirectX 11)
              </li>
            </ul>
            <a
              href="#cadastrar"
              className="btn-hmm"
              onClick={(e) => {
                e.preventDefault();
                alert(t.download.downloadAlert);
              }}
            >
              <Download size={18} />
              <span>{t.download.downloadBtn}</span>
            </a>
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
      </div>
    </section>
  );
}
