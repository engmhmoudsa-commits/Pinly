(() => {
  const root = document.documentElement;
  const system = window.matchMedia("(prefers-color-scheme: dark)");
  const locale = document.querySelector("#locale");
  const theme = document.querySelector("#theme");
  const pin = document.querySelector("#pin");
  const desktop = document.querySelector("#desktop");
  const status = document.querySelector("#demo-status");
  const shot = document.querySelector("#settings-shot");
  let language = new URLSearchParams(location.search).get("lang") === "ar" ? "ar" : "en";
  let setting = "system";
  function render() {
    const ar = language === "ar";
    const dark = setting === "dark" || (setting === "system" && system.matches);
    const pinned = pin.getAttribute("aria-pressed") === "true";
    root.lang = language;
    root.dir = ar ? "rtl" : "ltr";
    root.dataset.theme = dark ? "dark" : "light";
    document.title = ar ? "Pinly · ثبّت نافذتك في الأمام" : "Pinly · Keep a window on top";
    document.querySelectorAll("[data-en]").forEach(item => { item.textContent = item.dataset[language]; });
    document.querySelectorAll("[data-en-label]").forEach(item => { item.setAttribute("aria-label", item.dataset[language + "Label"]); });
    locale.textContent = ar ? "English" : "العربية";
    locale.setAttribute("aria-label", ar ? "التبديل إلى الإنجليزية" : "Switch to Arabic");
    const themeNames = ar ? {system:"النظام",light:"فاتح",dark:"داكن"} : {system:"System",light:"Light",dark:"Dark"};
    theme.textContent = (ar ? "المظهر: " : "Theme: ") + themeNames[setting];
    desktop.dataset.pinned = String(pinned);
    pin.setAttribute("aria-label", ar ? (pinned ? "فك تثبيت الملاحظات" : "تثبيت الملاحظات") : (pinned ? "Unpin notes" : "Pin notes above the workspace"));
    if (pinned) status.textContent = ar ? "الملاحظات مثبتة في الأمام. اضغط الدبوس لفك التثبيت." : "The note is pinned above the workspace. Click again to release it.";
    shot.src = "assets/settings-" + language + "-" + (dark ? "dark" : "light") + ".png";
    shot.alt = ar ? "نافذة إعدادات Pinly الفعلية" : "Actual Pinly settings window";
  }
  locale.addEventListener("click", () => { language = language === "en" ? "ar" : "en"; render(); });
  theme.addEventListener("click", () => { setting = {system:"light",light:"dark",dark:"system"}[setting]; render(); });
  pin.addEventListener("click", () => { pin.setAttribute("aria-pressed", pin.getAttribute("aria-pressed") === "false" ? "true" : "false"); render(); });
  system.addEventListener("change", render);
  render();
})();
