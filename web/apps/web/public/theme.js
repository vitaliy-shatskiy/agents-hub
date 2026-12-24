// A stored theme applies before first paint; a separate file because the CSP forbids inline scripts.
try {
  var t = localStorage.getItem("agents-hub.theme");
  if (t === "light" || t === "dark") document.documentElement.setAttribute("data-theme", t);
} catch {
  // storage blocked (private mode, a policy): the default theme stays
}
