/* MatCloud as an app (PWA): the service worker, the install button and the clean-up when somebody signs out.
   - The service worker (sw.js) keeps the shell of the app and the last history that was loaded, for offline use.
   - "App installieren": the browser offers it by an event; the button (data-pwa-install, in the user menu) is shown only when the browser can do it.
   - Signing out clears what the service worker kept on this device (the copies of pages and pictures belong to the person who was signed in) and ends
     the notifications of this browser. */
(function () {
  'use strict';

  if ('serviceWorker' in navigator && window.isSecureContext) {
    window.addEventListener('load', function () { navigator.serviceWorker.register('/sw.js').catch(function () { /* the app works without it */ }); });
  }

  var deferred = null;
  function installButtons(show) {
    Array.prototype.forEach.call(document.querySelectorAll('[data-pwa-install]'), function (b) { b.hidden = !show; });
  }

  window.addEventListener('beforeinstallprompt', function (e) {
    e.preventDefault();
    deferred = e;
    installButtons(true);
  });
  window.addEventListener('appinstalled', function () { deferred = null; installButtons(false); });
  document.addEventListener('click', function (e) {
    var button = e.target.closest && e.target.closest('[data-pwa-install]');
    if (!button || !deferred) { return; }
    deferred.prompt();
    deferred.userChoice.finally(function () { deferred = null; installButtons(false); });
  });

  // A subscription (Web Push) outlives the session: whoever uses this browser next would go on getting the notifications of the person who signed out. A
  // module has a worker of its own (/Family/sw.js, /Study/sw.js, /MatHealth/sw.js), so each registration is asked, and one that fails does not stop the others. The server of
  // the module drops the subscription when the push service says that it is gone.
  function endPush() {
    return navigator.serviceWorker.getRegistrations().then(function (registrations) {
      return Promise.all(registrations.map(function (registration) {
        return Promise.resolve()
          .then(function () { return registration.pushManager.getSubscription(); })
          .then(function (subscription) { return subscription && subscription.unsubscribe(); })
          .catch(function () { /* no push here, or the browser refuses */ });
      }));
    });
  }

  var leaving = false;
  document.addEventListener('submit', function (e) {
    var form = e.target;
    if (!form || !form.matches || !form.matches('[data-logout]')) { return; }
    // everything but the shell is the person's: the copies of pages and pictures, and what a module's own worker keeps (TapSale)
    if (window.caches) { caches.keys().then(function (keys) { keys.forEach(function (key) { if (key.indexOf('matcloud-') !== 0) { caches.delete(key); } }); }); }
    if (navigator.serviceWorker && navigator.serviceWorker.controller) { navigator.serviceWorker.controller.postMessage('mc-clear'); }
    if (e.defaultPrevented || !navigator.serviceWorker) { return; }
    // the form waits for the end of the notifications, two seconds at most: signing out always goes through
    e.preventDefault();
    if (leaving) { return; }
    leaving = true;
    var leave = function () { leaving = false; form.submit(); };
    Promise.race([Promise.resolve().then(endPush), new Promise(function (done) { setTimeout(done, 2000); })]).then(leave, leave);
  });
})();
