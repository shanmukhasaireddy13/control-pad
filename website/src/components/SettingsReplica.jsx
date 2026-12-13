export default function SettingsReplica({ config, onUpdate }) {
  return (
    <div className="settings-preview" aria-label="Control Pad settings preview">
      <div className="settings-topbar">
        <span className="settings-title">Touchpad Edge Control</span>
        <span className="settings-close" aria-hidden="true">×</span>
      </div>

      <div className="settings-group">
        <div className="settings-row">
          <span className="row-label row-label-strong">Enable edge controls</span>
          <button
            type="button"
            className={`apple-switch${config.enabled ? " is-on" : ""}`}
            role="switch"
            aria-checked={config.enabled}
            aria-label="Enable edge controls"
            onClick={() => onUpdate({ enabled: !config.enabled })}
          >
            <span className="switch-thumb" />
          </button>
        </div>

        <div className="settings-row">
          <span className="row-label">Edge width</span>
          <div className="segmented" role="radiogroup" aria-label="Edge width">
            {[5, 8, 12].map((w) => (
              <button
                key={w}
                type="button"
                role="radio"
                aria-checked={config.edgeWidthPercent === w}
                className={config.edgeWidthPercent === w ? "is-active" : ""}
                onClick={() => onUpdate({ edgeWidthPercent: w })}
              >
                {w}%
              </button>
            ))}
          </div>
        </div>

        <div className="settings-row">
          <span className="row-label">Sides</span>
          <div className="segmented" role="radiogroup" aria-label="Side mapping">
            <button
              type="button"
              role="radio"
              aria-checked={!config.swapSides}
              className={!config.swapSides ? "is-active" : ""}
              onClick={() => onUpdate({ swapSides: false })}
            >
              Brt / Vol
            </button>
            <button
              type="button"
              role="radio"
              aria-checked={config.swapSides}
              className={config.swapSides ? "is-active" : ""}
              onClick={() => onUpdate({ swapSides: true })}
            >
              Vol / Brt
            </button>
          </div>
        </div>
      </div>

      <div className="settings-group">
        <div className="settings-row">
          <span className="row-label">Clipboard corner</span>
          <div className="segmented" role="radiogroup" aria-label="Clipboard corner">
            {[
              { id: "right", label: "Right" },
              { id: "left", label: "Left" },
              { id: "off", label: "Off" }
            ].map((opt) => (
              <button
                key={opt.id}
                type="button"
                role="radio"
                aria-checked={config.clipboardCorner === opt.id}
                className={config.clipboardCorner === opt.id ? "is-active" : ""}
                onClick={() => onUpdate({ clipboardCorner: opt.id })}
              >
                {opt.label}
              </button>
            ))}
          </div>
        </div>

        <div className="settings-row">
          <span className="row-label">Freeze cursor while sliding</span>
          <button
            type="button"
            className={`apple-switch${config.freezeCursor ? " is-on" : ""}`}
            role="switch"
            aria-checked={config.freezeCursor}
            aria-label="Freeze cursor while sliding"
            onClick={() => onUpdate({ freezeCursor: !config.freezeCursor })}
          >
            <span className="switch-thumb" />
          </button>
        </div>
      </div>
    </div>
  );
}
