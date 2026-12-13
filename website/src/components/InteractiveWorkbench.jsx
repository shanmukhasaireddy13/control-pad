import { useCallback, useEffect, useRef, useState } from "react";

const CIRCUMFERENCE = 62.83;

export default function InteractiveWorkbench({ config }) {
  const trackpadRef = useRef(null);
  const cornerTimerRef = useRef(null);
  const cornerRafRef = useRef(null);
  const cornerStartRef = useRef(0);

  const [brightness, setBrightness] = useState(78);
  const [volume, setVolume] = useState(68);
  const [osdKind, setOsdKind] = useState("volume");
  const [osdValue, setOsdValue] = useState(68);
  const [readout, setReadout] = useState("Move pointer over an edge or corner");
  const [finger, setFinger] = useState({ visible: false, x: 50, y: 50 });
  const [activeZone, setActiveZone] = useState("none"); // "none" | "left" | "right" | "corner"
  const [cornerOffset, setCornerOffset] = useState(CIRCUMFERENCE);
  const [clipboardOpen, setClipboardOpen] = useState(false);

  const clearCornerHold = useCallback(() => {
    if (cornerTimerRef.current) {
      clearTimeout(cornerTimerRef.current);
      cornerTimerRef.current = null;
    }
    if (cornerRafRef.current) {
      cancelAnimationFrame(cornerRafRef.current);
      cornerRafRef.current = null;
    }
    setCornerOffset(CIRCUMFERENCE);
  }, []);

  useEffect(() => {
    return () => clearCornerHold();
  }, [clearCornerHold]);

  useEffect(() => {
    if (!config.enabled || config.clipboardCorner === "off") {
      clearCornerHold();
      setClipboardOpen(false);
    }
  }, [config.enabled, config.clipboardCorner, clearCornerHold]);

  const startCornerHold = useCallback(() => {
    if (cornerTimerRef.current || config.clipboardCorner === "off" || !config.enabled) return;

    cornerStartRef.current = performance.now();
    const tick = (now) => {
      const pct = Math.min(1, (now - cornerStartRef.current) / 240);
      setCornerOffset(Number((CIRCUMFERENCE * (1 - pct)).toFixed(2)));
      if (pct < 1 && cornerTimerRef.current) {
        cornerRafRef.current = requestAnimationFrame(tick);
      }
    };
    cornerRafRef.current = requestAnimationFrame(tick);

    cornerTimerRef.current = setTimeout(() => {
      cornerTimerRef.current = null;
      setClipboardOpen(true);
      setReadout("Opened Windows Clipboard (Win + V)");
    }, 240);
  }, [config.clipboardCorner, config.enabled]);

  const handlePadPointer = useCallback(
    (clientX, clientY) => {
      const pad = trackpadRef.current;
      if (!pad) return;

      const rect = pad.getBoundingClientRect();
      const xNorm = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
      const yNorm = Math.max(0, Math.min(1, (clientY - rect.top) / rect.height));

      setFinger({
        visible: true,
        x: Number((xNorm * 100).toFixed(2)),
        y: Number((yNorm * 100).toFixed(2))
      });

      if (!config.enabled) {
        setActiveZone("none");
        clearCornerHold();
        setReadout("Edge controls paused");
        return;
      }

      const edgeFrac = (config.edgeWidthPercent + 2) / 100;
      const inCorner =
        config.clipboardCorner !== "off" &&
        yNorm <= 0.24 &&
        ((config.clipboardCorner === "right" && xNorm >= 0.82) ||
          (config.clipboardCorner === "left" && xNorm <= 0.18));

      if (inCorner) {
        setActiveZone("corner");
        startCornerHold();
        setReadout("Hold corner 240ms for Clipboard History");
        return;
      }

      clearCornerHold();
      setClipboardOpen(false);

      const inLeft = xNorm <= edgeFrac;
      const inRight = xNorm >= 1 - edgeFrac;

      if (inLeft || inRight) {
        setActiveZone(inLeft ? "left" : "right");
        const isBrightness = config.swapSides ? inRight : inLeft;
        const pct = Math.round((1 - yNorm) * 100);
        if (isBrightness) {
          setBrightness(pct);
          setOsdKind("brightness");
          setOsdValue(pct);
          setReadout(`Adjusting brightness (${pct}%)`);
        } else {
          setVolume(pct);
          setOsdKind("volume");
          setOsdValue(pct);
          setReadout(`Adjusting volume (${pct}%)`);
        }
      } else {
        setActiveZone("none");
        setReadout(`Pointer free in center (X ${xNorm.toFixed(2)}, Y ${yNorm.toFixed(2)})`);
      }
    },
    [config.enabled, config.edgeWidthPercent, config.clipboardCorner, config.swapSides, clearCornerHold, startCornerHold]
  );

  const handleLeave = useCallback(() => {
    setFinger((prev) => ({ ...prev, visible: false }));
    setActiveZone("none");
    clearCornerHold();
    setClipboardOpen(false);
    setReadout("Move pointer over an edge or corner");
  }, [clearCornerHold]);

  const railWidth = `${Math.max(9, config.edgeWidthPercent + 2)}%`;
  const brightnessFilter = (0.45 + (brightness / 100) * 0.65).toFixed(2);
  const displayOsdValue = osdKind === "brightness" ? brightness : osdValue || volume;

  return (
    <div className="workbench" aria-label="Interactive touchpad simulator">
      <div
        className={`workbench-screen${clipboardOpen ? " has-clipboard" : ""}`}
        style={{ filter: `brightness(${brightnessFilter})` }}
      >
        <div className="screen-toolbar">
          <span className="screen-title">Interactive preview</span>
          <span className="screen-readout">{readout}</span>
        </div>

        <div className="osd-pill" data-kind={osdKind}>
          <div className="osd-top">
            <span className="osd-label-wrap">
              <svg className="osd-icon osd-icon-sun" width="18" height="18" viewBox="0 0 24 24" fill="none" aria-hidden="true">
                <circle cx="12" cy="12" r="4" stroke="currentColor" strokeWidth="1.75" />
                <path
                  d="M12 3v2M12 19v2M3 12h2M19 12h2M5.64 5.64l1.41 1.41M16.95 16.95l1.41 1.41M5.64 18.36l1.41-1.41M16.95 7.05l1.41-1.41"
                  stroke="currentColor"
                  strokeWidth="1.75"
                  strokeLinecap="round"
                />
              </svg>
              <svg className="osd-icon osd-icon-vol" width="18" height="18" viewBox="0 0 24 24" fill="none" aria-hidden="true">
                <path d="M4 9.5h3.5L12.5 5v14l-5-4.5H4v-5z" stroke="currentColor" strokeWidth="1.75" strokeLinejoin="round" />
                <path d="M16 9a4.5 4.5 0 0 1 0 6M18.5 6.5a8 8 0 0 1 0 11" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" />
              </svg>
              <span>{osdKind === "brightness" ? "Brightness" : "Volume"}</span>
            </span>
            <span className="osd-value">{displayOsdValue}%</span>
          </div>
          <div className="osd-track">
            <div className="osd-fill" style={{ width: `${displayOsdValue}%` }} />
          </div>
        </div>

        <div className={`clip-popover${clipboardOpen ? " is-open" : ""}`} aria-hidden={!clipboardOpen}>
          <div className="clip-header">
            <span>Windows Clipboard</span>
            <kbd>Win + V</kbd>
          </div>
          <div className="clip-list">
            <div className="clip-row">
              <span>TouchpadEdgeControl.exe</span>
              <span className="clip-meta">Just now</span>
            </div>
            <div className="clip-row">
              <span>control-pad/website/index.html</span>
              <span className="clip-meta">4m ago</span>
            </div>
          </div>
        </div>
      </div>

      <div className="trackpad-stage">
        <div
          className="trackpad-surface"
          ref={trackpadRef}
          onPointerMove={(e) => handlePadPointer(e.clientX, e.clientY)}
          onPointerDown={(e) => handlePadPointer(e.clientX, e.clientY)}
          onPointerLeave={handleLeave}
        >
          <div className={`edge-rail edge-left${activeZone === "left" ? " is-active" : ""}`} style={{ width: railWidth }}>
            <span className="rail-tag">{config.swapSides ? "Volume" : "Brightness"}</span>
          </div>
          <div className={`edge-rail edge-right${activeZone === "right" ? " is-active" : ""}`} style={{ width: railWidth }}>
            <span className="rail-tag">{config.swapSides ? "Brightness" : "Volume"}</span>
          </div>

          <div
            className={`corner-zone${config.clipboardCorner === "left" ? " is-left" : ""}${
              config.clipboardCorner === "off" ? " is-off" : ""
            }${activeZone === "corner" ? " is-active" : ""}`}
          >
            <svg className="corner-ring" width="28" height="28" viewBox="0 0 28 28" aria-hidden="true">
              <circle cx="14" cy="14" r="10" stroke="rgba(48, 209, 88, 0.25)" strokeWidth="2" fill="none" />
              <circle
                className="corner-progress"
                cx="14"
                cy="14"
                r="10"
                stroke="#30D158"
                strokeWidth="2"
                fill="none"
                strokeDasharray={CIRCUMFERENCE}
                strokeDashoffset={cornerOffset}
              />
            </svg>
            <span className="corner-tag">Win + V</span>
          </div>

          <div className="center-hint" style={{ opacity: finger.visible ? 0 : 1 }}>
            Drag vertically on an edge, or hover the top-right corner
          </div>
          <div
            className={`finger-dot${finger.visible ? " is-visible" : ""}`}
            style={{ left: `${finger.x}%`, top: `${finger.y}%` }}
          />
        </div>
      </div>
    </div>
  );
}
