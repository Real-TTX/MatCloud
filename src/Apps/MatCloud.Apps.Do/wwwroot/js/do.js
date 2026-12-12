/* MatCloud, MatDo: the pages of the tasks.
   - The check of a row ([data-do-toggle]) and the small actions of a row ([data-do-quiet], "Auf morgen") are sent in the background (the header
     X-Requested-With: fetch, the answer 204 or 409 with a message); the row lets go and the page loads its rows again. Without the script the forms work as
     they are.
   - The quick add ([data-do-quickadd]): while the line is typed, /live/do/parse says what MatDo's parser understood – the chips under the field and the
     marks in a mirror behind the text. Enter adds (Shift+Enter: a new line), Escape closes. After an add the same editor opens again for the next task.
   - Live: the page ([data-live], data-live-revision) waits on /live/do/revision?since=N; a newer revision loads the page again and replaces its parts
     ([data-live-part="key"]) – never while the person is typing in a quick add, drags a task (do-views.js) or a dialog is open. Offline it waits for "online"; after a sign-out (401)
     it stops. */
(function () {
  'use strict';

  if (!window.fetch) { return; }

  var root = document.querySelector('[data-live]');
  var revision = root ? Number(root.getAttribute('data-live-revision') || '0') : 0;
  var stopped = false;

  function sleep(ms) { return new Promise(function (resolve) { setTimeout(resolve, ms); }); }

  function toast(message, tone) {
    if (window.MatUi && window.MatUi.toast) { window.MatUi.toast(message, { tone: tone || 'error' }); }
  }

  // ---- live ----

  function typing() {
    var inputs = document.querySelectorAll('[data-do-qa-input]');
    for (var i = 0; i < inputs.length; i++) {
      if (inputs[i].value.trim().length > 0) { return true; }
    }
    var active = document.activeElement;
    return !!(active && active.closest && active.closest('form') && root && root.contains(active) && active.matches('input, textarea, select'));
  }

  function busy() {
    return typing() || document.body.hasAttribute('data-do-dragging') || !!document.querySelector('dialog[open], .mat-menu:not([hidden])');
  }

  function refresh() {
    if (!root) { return Promise.resolve(); }
    return fetch(location.href, { credentials: 'same-origin', headers: { 'Accept': 'text/html' }, cache: 'no-store' }).then(function (r) {
      if (r.status === 401 || r.redirected && /\/Account\/Login/.test(r.url)) { stopped = true; return; }
      if (!r.ok) { throw new Error('HTTP ' + r.status); }
      return r.text().then(function (html) {
        var next = new DOMParser().parseFromString(html, 'text/html');
        var fresh = next.querySelector('[data-live]');
        if (!fresh) { return; }
        var parts = root.querySelectorAll('[data-live-part]');
        for (var i = 0; i < parts.length; i++) {
          var key = parts[i].getAttribute('data-live-part');
          var freshPart = fresh.querySelector('[data-live-part="' + key + '"]');
          if (freshPart) { parts[i].replaceWith(document.importNode(freshPart, true)); }
        }
        // the numbers of the menu
        var nav = document.querySelector('[data-nav-panel="do"]');
        var freshNav = next.querySelector('[data-nav-panel="do"]');
        if (nav && freshNav) { nav.innerHTML = freshNav.innerHTML; }
        revision = Math.max(revision, Number(fresh.getAttribute('data-live-revision') || '0'));
        root.setAttribute('data-live-revision', String(revision));
        if (window.MatUi && window.MatUi.refresh) { window.MatUi.refresh(root); }
      });
    });
  }

  function loop() {
    if (!root) { return; }
    var failures = 0;
    (function next() {
      if (stopped || navigator.onLine === false) { return; }
      fetch('/live/do/revision?since=' + revision + '&timeout=25', { credentials: 'same-origin', headers: { 'Accept': 'application/json' }, cache: 'no-store' })
        .then(function (r) {
          if (r.status === 401 || r.status === 403) { stopped = true; return null; }
          if (!r.ok) { throw new Error('HTTP ' + r.status); }
          return r.json();
        })
        .then(function (answer) {
          failures = 0;
          if (!answer || answer.latest <= revision) { return; }
          var wait = function () { return busy() ? sleep(1500).then(wait) : refresh(); };
          return wait();
        })
        .catch(function () {
          failures++;
          return sleep(Math.min(30000, 1000 * Math.pow(2, Math.min(failures, 5))));
        })
        .then(next);
    })();
  }

  // the board and the calendar (do-views.js) load the parts again after a move
  window.MatCloudDo = { refresh: function () { return refresh().catch(function () { /* the loop tries again */ }); } };

  // ---- the actions of a row ----

  function send(form) {
    return fetch(form.action, {
      method: 'POST', body: new FormData(form), credentials: 'same-origin', cache: 'no-store',
      headers: { 'X-Requested-With': 'fetch', 'Accept': 'application/json' }
    }).then(function (r) {
      if (r.status === 204) { return true; }
      return r.json().catch(function () { return {}; }).then(function (body) { throw new Error(body && body.message || 'Das hat nicht geklappt.'); });
    });
  }

  document.addEventListener('submit', function (event) {
    var form = event.target;
    if (!(form instanceof HTMLFormElement) || !(form.hasAttribute('data-do-toggle') || form.hasAttribute('data-do-quiet'))) { return; }
    event.preventDefault();
    var row = form.closest('.mc-do-task');
    var check = form.querySelector('.mc-do-check');
    if (check) { check.classList.toggle('is-checked'); check.disabled = true; }
    send(form).then(function () {
      if (row) { row.classList.add('is-leaving'); }
      return sleep(180).then(refresh);
    }).catch(function (error) {
      if (check) { check.classList.toggle('is-checked'); check.disabled = false; }
      toast(error.message);
    });
  });

  // ---- the quick add ----

  function escapeHtml(text) {
    return text.replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; });
  }

  function icon(name) {
    return '<svg class="mat-icon" aria-hidden="true" focusable="false"><use href="#mat-i-' + name + '"></use></svg>';
  }

  function autosize(input) {
    input.style.height = 'auto';
    input.style.height = input.scrollHeight + 'px';
  }

  function setupQuickAdd(box) {
    var form = box.querySelector('[data-do-qa-form]');
    var input = box.querySelector('[data-do-qa-input]');
    var mirror = box.querySelector('[data-do-qa-mirror]');
    var chips = box.querySelector('[data-do-qa-chips]');
    var cancel = box.querySelector('[data-do-qa-cancel]');
    if (!form || !input) { return; }
    var timer = 0;
    var asked = 0;

    function paint(answer, text) {
      var marks = (answer && answer.marks || []).slice().sort(function (a, b) { return a.start - b.start; });
      var html = '';
      var at = 0;
      marks.forEach(function (m) {
        if (m.start < at || m.start + m.length > text.length) { return; }
        html += escapeHtml(text.slice(at, m.start)) + '<mark class="mc-do-hl--' + m.kind + '">' + escapeHtml(text.substr(m.start, m.length)) + '</mark>';
        at = m.start + m.length;
      });
      mirror.innerHTML = html + escapeHtml(text.slice(at)) + '​';
      chips.innerHTML = (answer && answer.chips || []).map(function (c) {
        return '<span class="mc-do-chip mc-do-chip--' + c.kind + '">' + icon(c.icon) + '<span>' + escapeHtml(c.text) + '</span></span>';
      }).join('');
    }

    function ask() {
      var text = input.value;
      if (text.trim().length === 0) { paint(null, text); return; }
      var mine = ++asked;
      var body = new FormData();
      body.append('text', text);
      var token = form.querySelector('input[name="__RequestVerificationToken"]');
      fetch('/live/do/parse', {
        method: 'POST', body: body, credentials: 'same-origin', cache: 'no-store',
        headers: { 'RequestVerificationToken': token ? token.value : '', 'Accept': 'application/json' }
      }).then(function (r) { return r.ok ? r.json() : null; })
        .then(function (answer) { if (mine === asked && answer) { paint(answer, input.value === text ? text : input.value); } })
        .catch(function () { /* the server reads the text the same way when it is sent */ });
    }

    input.addEventListener('input', function () {
      autosize(input);
      if (mirror) { paint(null, input.value); }
      clearTimeout(timer);
      timer = setTimeout(ask, 160);
    });

    input.addEventListener('keydown', function (event) {
      if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
        event.preventDefault();
        if (input.value.trim().length > 0) { form.requestSubmit ? form.requestSubmit() : form.submit(); }
      } else if (event.key === 'Escape') {
        event.preventDefault();
        close();
      }
    });

    form.addEventListener('submit', function () {
      try { sessionStorage.setItem('mc-do-qa-open', box.id); } catch (e) { /* private mode */ }
    });

    function close() {
      input.value = '';
      autosize(input);
      paint(null, '');
      box.open = false;
      var summary = box.querySelector('summary');
      if (summary) { summary.focus(); }
    }

    if (cancel) { cancel.addEventListener('click', close); }
    box.addEventListener('toggle', function () { if (box.open) { input.focus(); } });
  }

  var boxes = document.querySelectorAll('[data-do-quickadd]');
  for (var i = 0; i < boxes.length; i++) { setupQuickAdd(boxes[i]); }

  // the editor that just added a task opens again for the next one
  try {
    var again = sessionStorage.getItem('mc-do-qa-open');
    sessionStorage.removeItem('mc-do-qa-open');
    var box = again && document.getElementById(again);
    if (box && box.hasAttribute('data-do-quickadd')) {
      box.open = true;
      var field = box.querySelector('[data-do-qa-input]');
      if (field) { field.focus(); }
    }
  } catch (e) { /* private mode */ }
  var open = document.querySelector('[data-do-quickadd][open] [data-do-qa-input]');
  if (open && document.activeElement === document.body) { open.focus(); }

  // ---- start ----

  window.addEventListener('online', function () { refresh().catch(function () { /* the loop tries again */ }).then(loop); });
  document.addEventListener('visibilitychange', function () {
    if (document.visibilityState === 'visible' && !busy()) { refresh().catch(function () { /* the loop tries again */ }); }
  });
  loop();
})();
