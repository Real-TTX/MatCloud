/* MatCloud, ThixNote: a protected note (.txts) is opened and saved ONLY in the browser; the password and the text never go to the server.
   The format is ThixNote's (ThixNote.Domain NoteEncryption): note-crypt-core.js reads and writes it (loaded before this file).
   Saving keeps the salt and the iterations (the same password), takes a fresh nonce, and decrypts the result once more before it is sent. */
(function () {
  'use strict';

  var root = document.querySelector('[data-note-crypt]');
  if (!root) { return; }

  var unlockForm = root.querySelector('[data-note-unlock]');
  var editor = root.querySelector('[data-note-editor]');
  var password = root.querySelector('[data-note-password]');
  var error = root.querySelector('[data-note-error]');
  var plain = root.querySelector('[data-note-plain]');
  var bytesField = root.querySelector('[data-note-bytes]');
  var state = null; // { key, iterations, salt } after the unlock

  var core = window.NoteCryptCore;
  var fromBase64 = core.fromBase64, toBase64 = core.toBase64, parse = core.parse, deriveKey = core.deriveKey, decrypt = core.decrypt, encrypt = core.encrypt;

  function showError(text) {
    error.textContent = text;
    error.hidden = !text;
  }

  function busy(form, on) {
    var button = form.querySelector('button[type=submit]');
    if (button) { button.disabled = on; button.classList.toggle('is-loading', on); }
  }

  if (!window.crypto || !crypto.subtle) {
    showError('Dieser Browser kann die Notiz nicht entschlüsseln (die Seite braucht HTTPS).');
    return;
  }

  unlockForm.addEventListener('submit', function (e) {
    e.preventDefault();
    showError('');
    if (!password.value) { showError('Bitte das Kennwort eingeben.'); password.focus(); return; }
    var file;
    try { file = parse(fromBase64(root.getAttribute('data-bytes') || '')); } catch (x) { showError('Diese Notiz ist keine gültige verschlüsselte ThixNote-Datei.'); return; }
    busy(unlockForm, true);
    deriveKey(password.value, file.salt, file.iterations)
      .then(function (key) {
        return decrypt(key, file).then(function (text) {
          state = { key: key, iterations: file.iterations, salt: file.salt };
          password.value = '';
          plain.value = text;
          unlockForm.hidden = true;
          editor.hidden = false;
          // the editor (note-editor.js) counts from here and warns before this text is left unsaved
          plain.dispatchEvent(new CustomEvent('note:loaded'));
          // while the note is open, its own buttons (save, lock) are the ones that count
          var actions = document.querySelector('[data-note-actions]');
          if (actions) { actions.hidden = true; }
          plain.focus();
        });
      })
      .catch(function () { showError('Das Kennwort stimmt nicht.'); password.select(); })
      .then(function () { busy(unlockForm, false); });
  });

  editor.addEventListener('submit', function (e) {
    if (bytesField.value) { return; } // encrypted already: let it go
    e.preventDefault();
    if (!state) { return; }
    busy(editor, true);
    var text = plain.value;
    encrypt(state.key, state.iterations, state.salt, text)
      .then(function (file) {
        // decrypt once more before anything leaves the page: a wrong file would reach every device
        return decrypt(state.key, parse(file)).then(function (check) {
          if (check !== text) { throw new Error('check'); }
          bytesField.value = toBase64(file);
          editor.submit();
        });
      })
      .catch(function () { busy(editor, false); notice('Die Notiz konnte nicht verschlüsselt werden; nichts wurde gespeichert.'); });
  });

  function notice(text) {
    if (window.MatUi && MatUi.toast) { MatUi.toast(text, { tone: 'danger' }); } else { plain.setAttribute('aria-invalid', 'true'); plain.title = text; }
  }
})();
