const SettingsPages = (function () {
  const V = CalendarViews,
    M = CalendarModel;
  const categories = { default: "默认", work: "工作", personal: "个人" };
  const tones = { soft: "轻点", chime: "双音", clear: "清脆" };
  function toggle(group, key, title, value, extra = "") {
    const id = `pref-${group}-${key}`;
    return `<div class="option-row"><label class="option-label" for="${id}">${title}</label><div class="row-controls">${extra}<button type="button" role="switch" class="switch" id="${id}" data-pref="${group}.${key}" aria-label="${title}" aria-checked="${value}"><i></i></button></div></div>`;
  }
  function link(action, label) {
    return `<button type="button" class="text-button" data-action="${action}">${label}</button>`;
  }
  function select(group, key, title, values, selected) {
    return `<label class="option-row"><span>${title}</span><select data-choice="${group}.${key}">${V.options(values, selected)}</select></label>`;
  }
  function section(title, body) {
    return `<section class="option-group"><h3>${title}</h3>${body}</section>`;
  }
  function holidayStatus(check) {
    return check === "checking" ? "正在同步…" :
      check === "complete" ? "离线演示 · 2026、2027 年均为第 1 版" : "离线演示 · 已内置 2026、2027 年安排";
  }
  function calendar(state) {
    const c = state.calendar,
      t = (key, title, extra) => toggle("calendar", key, title, c[key], extra);
    const weekOptions = Object.fromEntries([...M.weekdayNames].map((v, i) => [i, "星期" + v]));
    const group = section(
      "日期与日历内容",
      [
        t("showLunar", "显示农历和节日信息"),
        t("showAdjustments", "显示调休安排"),
        t("showOutside", "显示非当前月日期"),
        t("snapMonths", "滚动后对齐月份"),
        t("hour12", "使用 12 小时制"),
        t("showWeeks", "显示周数", link("week-range", c.weekRange ? "已设日期范围" : "自定日期范围")),
        select("calendar", "weekStart", "一周开始于", weekOptions, c.weekStart),
        t("showWeather", "显示天气预报"),
      ].join(""),
    );
    const cli = section(
      "CLI 命令行",
      select("calendar", "cliCategory", "新建日程的默认日历分类", categories, c.cliCategory) +
        `<div class="option-note">${link("cli-example", "试建命令行示例日程")}</div>`,
    );
    const cards = [
      ["tint", "浅色标记"],
      ["solid", "实色填充"],
    ]
      .map(
        ([v, label]) =>
          `<button type="button" class="agenda-style ${v}" data-agenda-style="${v}" aria-pressed="${c.itemStyle === v}"><strong>${label}</strong>${[
            ["项目讨论", "09:00"],
            ["阅读时间", "15:00"],
            ["整理资料", "17:30"],
          ]
            .map(([n, time], i) => `<span class="sample-${i}">${n}<small>${time}</small></span>`)
            .join("")}</button>`,
      )
      .join("");
    return V.settingsFrame(
      "日历设置",
      "calendarSettings",
      group + `<section class="option-group" aria-labelledby="holiday-heading">
        <div class="holiday-row"><h3 id="holiday-heading">官方放假调休</h3>
        <button type="button" class="text-button" data-action="sync-holidays"${state.holidayCheck === "checking" ? " disabled" : ""}>立即同步</button></div>
        <p class="holiday-status muted" role="status" data-holiday-status>${holidayStatus(state.holidayCheck)}</p>
      </section>` + cli + section("日程内容", `<div class="agenda-styles">${cards}</div>`),
    );
  }
  function general(state) {
    const g = state.general,
      t = (key, title, extra) => toggle("general", key, title, g[key], extra);
    return V.settingsFrame(
      "软件设置",
      "general",
      section(
        "启动与常驻",
        t("autoStart", "随系统自动运行", link("login-preview", "模拟登录")) +
          t("trayIcon", "在系统托盘显示图标"),
      ) +
        section(
          "窗口行为",
          t("closeOnBlur", "点击月历外自动收起") +
            t("closeRelated", "关闭日历时同时关闭其他窗口") +
            t("rememberPosition", "记忆上次日历位置"),
        ) +
        section("隐私保护", t("privacy", "启用隐私锁", g.privacy ? link("lock-now", "立即锁定") : "")) +
        section("操作反馈", t("completionSound", "待办完成提示音", link("sound-settings", "声音设置"))),
    );
  }
  const breakPresets = [
    ["classic", "经典护眼 10/30", { miniInterval: 10, miniDuration: 20, miniLead: 10, miniPostpone: 2, longInterval: 30, longDuration: 5, longLead: 30, longPostpone: 5, longAfterMiniCount: 2, idlePauseAfter: 5 }],
    ["focus", "专注办公 20/60", { miniInterval: 20, miniDuration: 20, miniLead: 15, miniPostpone: 3, longInterval: 60, longDuration: 5, longLead: 30, longPostpone: 5, longAfterMiniCount: 2, idlePauseAfter: 5 }],
    ["pomodoro", "番茄节奏 25/50", { miniInterval: 25, miniDuration: 30, miniLead: 15, miniPostpone: 5, longInterval: 50, longDuration: 5, longLead: 30, longPostpone: 5, longAfterMiniCount: 1, idlePauseAfter: 5 }],
  ];
  function breaks(state) {
    const b = state.breaks,
      t = (key, title, extra) => toggle("breaks", key, title, b[key], extra),
      field = (key, title, value, unit, min = 1, disabled = false) =>
        `<label class="break-field${disabled ? " is-disabled" : ""}"><span>${title}</span><span class="break-field-ctrl"><input type="number" min="${min}" max="999" data-break="${key}" value="${value}"${disabled ? ' disabled title="严格模式下已停用延后"' : ""}><small>${unit}</small></span></label>`;
    const tone = !b.enabled ? "muted" : b.strictMode ? "strict" : "active";
    const summaryText = b.enabled
      ? `每 ${b.miniInterval} 分钟短休 ${b.miniDuration} 秒 · 累计 ${b.longInterval} 分钟且完成 ${b.longAfterMiniCount} 次短休后长休 ${b.longDuration} 分钟`
      : "已关闭 · 开启后会在后台按工作时长提醒起身活动";
    const summaryIcon = !b.enabled ? "info" : b.strictMode ? "monitor" : "clock";
    const activePreset = breakPresets.find(([, , p]) => Object.entries(p).every(([k, v]) => Number(b[k]) === v))?.[0] || "";
    const chips = breakPresets
      .map(([id, label]) => `<button type="button" class="secondary break-chip" data-break-preset="${id}" aria-pressed="${activePreset === id}">${label}</button>`)
      .join("");
    const idleInline = `<span class="break-idle-inline${b.pauseOnIdle ? "" : " is-disabled"}"><span>空闲超过</span><input type="number" min="1" max="999" data-break="idlePauseAfter" value="${b.idlePauseAfter}" aria-label="空闲阈值"${b.pauseOnIdle ? "" : " disabled"}><span>分钟</span></span>`;
    return V.settingsFrame(
      "健康休息",
      "breaks",
      `<section class="option-group break-hero">
        ${t("enabled", "启用健康休息提醒")}
        <div class="break-summary" data-tone="${tone}" role="status">
          ${V.icon(summaryIcon, 15)}
          <span>${summaryText}</span>
          ${b.enabled && b.strictMode ? '<em class="break-strict-pill">全屏强制</em>' : ""}
        </div>
        <div class="break-presets">
          <span class="break-presets-label">推荐节律</span>
          <div class="break-presets-list">${chips}</div>
          <button type="button" class="secondary break-chip break-reset" data-break-preset="reset">恢复默认</button>
        </div>
      </section>
      <section class="option-group break-rhythm-card" data-enabled="${b.enabled}">
        <div class="break-head">
          <div><h3>短休息<span class="break-badge is-accent">高频护眼</span></h3><small>每轮工作结束后提醒起身活动</small></div>
        </div>
        <div class="break-grid">
          ${field("miniInterval", "工作间隔", b.miniInterval, "分钟")}
          ${field("miniDuration", "休息时长", b.miniDuration, "秒")}
          ${field("miniLead", "提前提示", b.miniLead, "秒", 0)}
          ${field("miniPostpone", "延后时长", b.miniPostpone ?? 2, "分钟", 1, b.strictMode)}
        </div>
        <hr class="break-divider">
        <div class="break-head">
          <div><h3>长休息<span class="break-badge">深度放松</span></h3><small>累计工作与短休次数均达标后触发</small></div>
        </div>
        <div class="break-grid">
          ${field("longInterval", "累计工作", b.longInterval, "分钟")}
          ${field("longDuration", "休息时长", b.longDuration, "分钟")}
          ${field("longLead", "提前提示", b.longLead, "秒", 0)}
          ${field("longPostpone", "延后时长", b.longPostpone ?? 5, "分钟", 1, b.strictMode)}
          ${field("longAfterMiniCount", "触发前短休", b.longAfterMiniCount, "次")}
          <div class="break-hint">提前提示填 0 关闭预告；严格模式停用延后</div>
        </div>
      </section>
      <section class="option-group break-mode-card" data-enabled="${b.enabled}">
        ${t("strictMode", "严格模式（强制休息）", b.strictMode ? link("break-preview", "预览严格休息") : "")}
        <p class="break-subnote">短休息与长休息均全屏倒计时，停用延后和跳过，Windows 版会在所有显示器全屏显示。</p>
        <hr class="break-divider">
        ${t("pauseOnIdle", "电脑空闲时暂停计时", idleInline)}
        <p class="break-subnote">连续无键鼠操作达到阈值后自动暂停，恢复操作后继续累计。</p>
      </section>`,
    );
  }
  function breakPreview(inProgress, seconds) {
    return `<div class="panel-head"><h2 tabindex="-1">${inProgress ? "短休息" : "即将开始短休息"}</h2></div>
      <div class="dialog-body">
        <p><span role="timer" data-break-preview>${seconds}</span> 秒后${inProgress ? "结束" : "开始"}。</p>
        <p class="muted">此预览缩短了倒计时，仅在当前网页中演示。</p>
        ${inProgress ? "" : '<div class="form-actions"><button class="primary" type="button" data-action="break-preview-start">开始休息</button></div>'}
      </div>`;
  }
  function weekForm(range) {
    return `<form id="range-form"><div class="panel-head"><h2>周数日期范围</h2>${V.button("dismiss", "关闭", "close")}</div><div class="form-body">
      <label class="field">开始日期<input type="date" name="from" required min="2026-01-01" max="2027-12-31" value="${V.e(range?.from || "2026-09-01")}"></label>
      <label class="field">结束日期<input type="date" name="to" required min="2026-01-01" max="2027-12-31" value="${V.e(range?.to || "2027-01-15")}"></label>
      <p class="muted" id="range-description">保留 ISO 周号。只有与起止日期相交的星期行显示周数。</p><p class="form-error" role="alert"></p>
      <div class="form-actions"><button class="text-button" type="button" data-action="reset-range">显示全年周数</button><span class="spacer"></span><button type="submit" class="primary">应用范围</button></div></div></form>`;
  }
  function soundForm(state) {
    const g = state.general;
    return `<div class="panel-head"><h2>声音设置</h2>${V.button("dismiss", "关闭", "close")}</div><div class="form-body"><label class="field">提示音<select id="sound-tone">${V.options(tones, g.tone)}</select></label><label class="field">音量 <output id="sound-level">${g.volume}%</output><input id="sound-volume" type="range" min="0" max="100" step="5" value="${g.volume}"></label><div class="form-actions"><button class="secondary" type="button" data-action="preview-sound">${V.icon("sound", 15)} 试听</button><button class="primary" type="button" data-action="dismiss">完成</button></div></div>`;
  }
  function pinForm(mode) {
    const setup = mode === "setup",
      title = setup ? "启用隐私锁" : mode === "disable" ? "关闭隐私锁" : "解锁个人日历";
    return `<form id="pin-form"><div class="panel-head"><h2>${title}</h2>${V.button("dismiss", "关闭", "close")}</div><div class="form-body"><p class="muted">${setup ? "输入本次演示专用的 4 至 8 位数字。刷新页面后清除。" : "请输入本次演示设置的 PIN。"}</p><label class="field">演示 PIN<input name="pin" type="password" inputmode="numeric" pattern="[0-9]{4,8}" minlength="4" maxlength="8" autocomplete="off" required></label>${setup ? '<label class="field">再输入一次<input name="confirmation" type="password" inputmode="numeric" pattern="[0-9]{4,8}" maxlength="8" autocomplete="off" required></label>' : ""}<p class="form-error" role="alert"></p><div class="form-actions"><button class="secondary" type="button" data-action="dismiss">取消</button><button class="primary" type="submit">${setup ? "启用" : title}</button></div></div></form>`;
  }
  return { calendar, general, breaks, breakPreview, holidayStatus, weekForm, soundForm, pinForm, categories, tones };
})();
