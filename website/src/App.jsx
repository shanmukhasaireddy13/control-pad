import { useCallback, useEffect, useState } from "react";
import InteractiveWorkbench from "./components/InteractiveWorkbench.jsx";
import SettingsReplica from "./components/SettingsReplica.jsx";

const GITHUB_REPO_URL = "https://github.com/shanmukhasaireddy13/control-pad";
const RELEASE_EXE_URL = "https://github.com/shanmukhasaireddy13/control-pad/releases/latest/download/TouchpadEdgeControl.exe";

export default function App() {
  const [scrolled, setScrolled] = useState(false);
  const [config, setConfig] = useState({
    enabled: true,
    edgeWidthPercent: 8,
    swapSides: false,
    clipboardCorner: "right",
    freezeCursor: true
  });

  useEffect(() => {
    const onScroll = () => setScrolled(window.scrollY > 12);
    window.addEventListener("scroll", onScroll, { passive: true });
    onScroll();
    return () => window.removeEventListener("scroll", onScroll);
  }, []);

  const updateConfig = useCallback((patch) => {
    setConfig((prev) => ({ ...prev, ...patch }));
  }, []);

  return (
    <>
      <header className={`site-header${scrolled ? " is-scrolled" : ""}`}>
        <div className="container header-inner">
          <a className="brand" href="#top" aria-label="Control Pad home">
            <svg className="brand-mark" width="22" height="22" viewBox="0 0 24 24" fill="none" aria-hidden="true">
              <rect x="2" y="4" width="20" height="16" rx="4" stroke="currentColor" strokeWidth="1.75" />
              <line x1="6" y1="8.5" x2="6" y2="15.5" stroke="#F5F5F7" strokeWidth="2.2" strokeLinecap="round" />
              <line x1="18" y1="8.5" x2="18" y2="15.5" stroke="#0A84FF" strokeWidth="2.2" strokeLinecap="round" />
            </svg>
            <span>Control Pad</span>
          </a>

          <nav className="nav-links" aria-label="Primary">
            <a href="#precision">Gestures</a>
            <a href="#architecture">Performance</a>
            <a href="#download">Download</a>
            <a href={GITHUB_REPO_URL} target="_blank" rel="noreferrer">GitHub</a>
          </nav>

          <a className="header-cta" href={RELEASE_EXE_URL}>Get the app</a>
        </div>
      </header>

      <main id="top">
        <section className="hero">
          <div className="container hero-inner">
            <h1 className="hero-title">Every edge of your touchpad at work</h1>
            <p className="hero-subtitle">
              Glide the left edge for brightness, the right for volume, and hold the top corner for clipboard history.
            </p>
            <div className="hero-actions">
              <a className="btn-primary" href={RELEASE_EXE_URL}>Download for Windows</a>
            </div>

            <InteractiveWorkbench config={config} />
          </div>
        </section>

        <section className="section" id="precision">
          <div className="container split-layout">
            <div className="split-copy">
              <h2>Built for real touchpad geometry</h2>
              <p>
                Normal pointer sweeps often start near a corner and move diagonally toward the middle of the pad. Control
                Pad measures horizontal drift alongside vertical travel so only intentional edge slides trigger volume or
                brightness.
              </p>
              <ul className="feature-list">
                <li>
                  <strong>Strict vertical corridor</strong>
                  <span>
                    Requires vertical motion at least 2.2 times faster than horizontal drift and releases immediately if
                    your finger moves inward.
                  </span>
                </li>
                <li>
                  <strong>Temporary cursor freeze</strong>
                  <span>
                    Holds the pointer steady while an edge slide is locked, then detaches the low-level mouse hook the
                    moment you lift.
                  </span>
                </li>
                <li>
                  <strong>Native Windows shortcuts</strong>
                  <span>
                    Rest one finger in the top-right corner for 240ms to open Windows Clipboard History without
                    triggering a tap click.
                  </span>
                </li>
              </ul>
            </div>

            <SettingsReplica config={config} onUpdate={updateConfig} />
          </div>
        </section>

        <section className="section section-surface" id="architecture">
          <div className="container">
            <h2 className="section-heading">Silent in the tray until you touch an edge</h2>
            <p className="section-lead">
              Background utilities should never cost battery or clutter your taskbar. Every listener in Control Pad is
              event-driven and stays asleep at zero percent CPU when idle.
            </p>

            <div className="architecture-rows">
              <div className="arch-row">
                <h3>Zero polling timers at rest</h3>
                <p>
                  Watchdog timers activate only during an edge drag or corner hold and stop the instant your finger
                  leaves the pad.
                </p>
              </div>
              <div className="arch-row">
                <h3>Sub-10 MB tray memory</h3>
                <p>
                  The settings window disposes its controls when hidden and trims its working set, keeping the tray icon
                  around 9.8 MB.
                </p>
              </div>
              <div className="arch-row">
                <h3>Open source on GitHub</h3>
                <p>
                  Inspect every Win32 Raw Input, Core Audio, and WMI call directly in the MIT-licensed repository and
                  build from source anytime.
                </p>
              </div>
            </div>
          </div>
        </section>

        <section className="section" id="download">
          <div className="container download-block">
            <div className="download-copy">
              <h2>Ready in a single executable</h2>
              <p>
                No installer, no background service, and no taskbar icon. Launch it once, adjust your preferred edge
                width from the tray, and toggle Windows startup whenever you want.
              </p>
              <a className="btn-primary" href={RELEASE_EXE_URL}>Download TouchpadEdgeControl.exe</a>
            </div>
            <ul className="requirements-list">
              <li>Windows 10 or Windows 11 laptop with a Precision Touchpad</li>
              <li>.NET 10 Desktop Runtime installed on the system</li>
              <li>
                Open-source MIT project hosted at{" "}
                <a className="inline-link" href={GITHUB_REPO_URL} target="_blank" rel="noreferrer">
                  github.com/shanmukhasaireddy13/control-pad
                </a>
              </li>
            </ul>
          </div>
        </section>
      </main>

      <footer className="site-footer">
        <div className="container footer-inner">
          <span>Control Pad</span>
          <div className="footer-links">
            <a href={GITHUB_REPO_URL} target="_blank" rel="noreferrer">GitHub</a>
            <a href={`${GITHUB_REPO_URL}/releases`} target="_blank" rel="noreferrer">Releases</a>
            <span>MIT License</span>
          </div>
        </div>
      </footer>
    </>
  );
}
