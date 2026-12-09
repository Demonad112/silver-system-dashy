// Board keyboard map. No inline handlers: CSP allows scripts from this origin only.
// j/k move, Enter opens (native on the focused link), / palette, 1/2/3 views, c log a call, l lock.
// "a" is reserved for approvals (B10).
(function () {
  "use strict";

  function typing(target) {
    if (!target) { return false; }
    var tag = target.tagName;
    return tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || target.isContentEditable;
  }

  function rows() {
    return Array.prototype.slice.call(document.querySelectorAll("[data-nav-row]"));
  }

  var current = -1;

  function select(index) {
    var all = rows();
    if (all.length === 0) { return; }
    if (index < 0) { index = 0; }
    if (index >= all.length) { index = all.length - 1; }
    if (current >= 0 && all[current]) { all[current].classList.remove("is-selected"); }
    current = index;
    var row = all[current];
    row.classList.add("is-selected");
    var link = row.querySelector("a, button");
    if (link) { link.focus(); } else { row.scrollIntoView({ block: "nearest" }); }
  }

  var palette = document.getElementById("palette");
  var input = document.getElementById("palette-input");

  function filterPalette() {
    if (!input) { return; }
    var q = input.value.trim().toLowerCase();
    var items = document.querySelectorAll("#palette-list li");
    Array.prototype.forEach.call(items, function (li) {
      li.hidden = q.length > 0 && li.textContent.toLowerCase().indexOf(q) === -1;
    });
  }

  function openPalette() {
    if (!palette || palette.open) { return; }
    palette.showModal();
    if (input) { input.value = ""; filterPalette(); input.focus(); }
  }

  if (input) {
    input.addEventListener("input", filterPalette);
    input.addEventListener("keydown", function (e) {
      if (e.key === "Enter") {
        var first = document.querySelector("#palette-list li:not([hidden]) a");
        if (first) { e.preventDefault(); window.location.assign(first.getAttribute("href")); }
      }
    });
  }

  var opener = document.querySelector(".palette-open");
  if (opener) { opener.addEventListener("click", openPalette); }

  document.addEventListener("keydown", function (e) {
    if (e.ctrlKey || e.metaKey || e.altKey) { return; }
    if (palette && palette.open) { return; }
    if (typing(e.target)) { return; }
    switch (e.key) {
      case "j": e.preventDefault(); select(current + 1); break;
      case "k": e.preventDefault(); select(current - 1); break;
      case "/": e.preventDefault(); openPalette(); break;
      case "1": case "2": case "3": {
        var link = document.querySelector(".views a[data-key=\"" + e.key + "\"]");
        if (link) { e.preventDefault(); window.location.assign(link.getAttribute("href")); }
        break;
      }
      case "c": {
        var log = document.querySelector("a.log-call");
        if (log) { e.preventDefault(); window.location.assign(log.getAttribute("href")); }
        break;
      }
      case "l": {
        var lock = document.querySelector(".lock-form");
        if (lock) { e.preventDefault(); lock.requestSubmit(); }
        break;
      }
      default: break;
    }
  });
})();

// Unlock: B04's host answers POST /_board/unlock with plain text, so submit it in the background
// and reload the board. Without script the form still posts and the user navigates back.
(function () {
  "use strict";
  var form = document.querySelector(".unlock-form");
  if (!form) { return; }
  form.addEventListener("submit", function (e) {
    e.preventDefault();
    fetch(form.getAttribute("action"), { method: "POST", credentials: "same-origin" })
      .then(function (r) { if (r.ok) { window.location.assign("/"); } });
  });
})();

// Quick-log timer (B07): shows time since the form opened. The server times the call from the hidden start field,
// so this display is a convenience and the form works without script.
(function () {
  "use strict";
  var el = document.getElementById("call-timer");
  if (!el) { return; }
  var started = Date.parse(el.getAttribute("data-started"));
  if (isNaN(started)) { return; }
  function tick() {
    var s = Math.max(0, Math.floor((Date.now() - started) / 1000));
    var m = Math.floor(s / 60);
    var r = s % 60;
    el.textContent = m + ":" + (r < 10 ? "0" : "") + r;
  }
  tick();
  window.setInterval(tick, 1000);
})();
