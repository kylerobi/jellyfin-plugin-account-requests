(function () {
  'use strict';
  var S = window.AccountRequestsSettings || {};
  function $(id) { return document.getElementById(id); }
  function lower(list) { return (list || []).map(function (x) { return String(x).toLowerCase(); }); }

  var words = lower(S.blockedNameWords), fulls = lower(S.blockedFullNames), domains = lower(S.blockedDomains),
      emailUsers = lower(S.blockedEmailUsers), allowed = lower(S.allowedDomains);

  document.title = S.title || 'Request an account';
  $('Title').textContent = S.title || 'Request an account';
  $('Intro').textContent = S.intro || '';
  $('PasswordHint').textContent = 'At least ' + (S.minPasswordLength || 8) + ' characters.';

  if (!S.acceptRequests) {
    ['StepOne', 'StepTwo', 'Steps'].forEach(function (id) { $(id).classList.add('ar-hidden'); });
    $('Closed').classList.remove('ar-hidden');
    return;
  }

  function collapse(s) { return String(s || '').trim().replace(/\s+/g, ' '); }

  // Same rules the server applies (SignupGuard.cs); the server has the final say.
  function checkName(first, last) {
    var parts = [[first, 'first name'], [last, 'last name']];
    for (var i = 0; i < parts.length; i++) {
      var v = parts[i][0], label = parts[i][1];
      if (v.length < 2) return ['Please enter your real ' + label + '.', i === 0 ? 'FirstName' : 'LastName'];
      if (!/^[\p{L}\p{M}][\p{L}\p{M} '’.\-]*$/u.test(v)) return ['Your ' + label + ' can only contain letters, spaces, hyphens, apostrophes and full stops.', i === 0 ? 'FirstName' : 'LastName'];
      var letters = v.toLowerCase().replace(/[^\p{L}]/gu, '');
      if (letters.length < 2 || /^(.)\1*$/u.test(letters) || words.indexOf(v.toLowerCase()) >= 0) return ['Please enter your real ' + label + '.', i === 0 ? 'FirstName' : 'LastName'];
    }
    if (fulls.indexOf((first + ' ' + last).toLowerCase()) >= 0) return ['Please enter your real name.', 'FirstName'];
    return null;
  }

  function checkEmail(email) {
    var re = /^[A-Za-z0-9._%+'\-]+@[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?)*\.[A-Za-z]{2,}$/;
    if (email.length > 254 || !re.test(email) || email.indexOf('..') >= 0) return 'Please enter a valid email address.';
    var at = email.lastIndexOf('@'), user = email.slice(0, at).toLowerCase(), domain = email.slice(at + 1).toLowerCase();
    if (allowed.length && allowed.indexOf(domain) < 0) return 'Email addresses from that domain aren\'t accepted here.';
    if (domains.indexOf(domain) >= 0) return 'Please use your own email address, not a throwaway or example one.';
    if (emailUsers.indexOf(user) >= 0) return 'Please use your own email address.';
    return null;
  }

  function mark(ids, bad) { ids.forEach(function (id) { $(id).classList.toggle('bad', bad.indexOf(id) >= 0); }); }

  function showStep(n) {
    $('StepOne').classList.toggle('ar-hidden', n !== 1);
    $('StepTwo').classList.toggle('ar-hidden', n !== 2);
    var dots = $('Steps').children;
    dots[1].classList.toggle('on', n === 2);
    (n === 1 ? $('FirstName') : $('Username')).focus();
    if (n === 2) renderCaptcha();
  }

  var details = null;

  // Optional Cloudflare Turnstile check, shown on step 2.
  var captcha = { key: S.turnstileSiteKey || '', widget: null, token: null, loading: false };

  function renderCaptcha() {
    if (!captcha.key || captcha.widget !== null) return;
    $('Captcha').classList.remove('ar-hidden');
    if (!window.turnstile) {
      if (!captcha.loading) {
        captcha.loading = true;
        window.arTurnstileReady = renderCaptcha;
        var sc = document.createElement('script');
        sc.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit&onload=arTurnstileReady';
        sc.async = true;
        sc.onerror = function () { $('ErrorTwo').textContent = 'Couldn\'t load the "I\'m not a robot" check. Check your connection or ad blocker and reload.'; };
        document.head.appendChild(sc);
      }
      return;
    }
    captcha.widget = window.turnstile.render('#Captcha', {
      sitekey: captcha.key,
      theme: 'dark',
      callback: function (t) { captcha.token = t; if (/robot/.test($('ErrorTwo').textContent)) $('ErrorTwo').textContent = ''; },
      'expired-callback': function () { captcha.token = null; },
      'error-callback': function () { captcha.token = null; }
    });
  }

  function resetCaptcha() {
    captcha.token = null;
    if (captcha.widget !== null && window.turnstile) window.turnstile.reset(captcha.widget);
  }

  $('StepOne').addEventListener('submit', function (e) {
    e.preventDefault();
    var first = collapse($('FirstName').value), last = collapse($('LastName').value), email = $('Email').value.trim();
    var ids = ['FirstName', 'LastName', 'Email'];
    var n = checkName(first, last);
    if (n) { $('ErrorOne').textContent = n[0]; mark(ids, [n[1]]); $(n[1]).focus(); return; }
    var em = checkEmail(email);
    if (em) { $('ErrorOne').textContent = em; mark(ids, ['Email']); $('Email').focus(); return; }
    mark(ids, []);
    $('ErrorOne').textContent = '';
    details = { firstName: first, lastName: last, email: email };
    showStep(2);
  });

  $('BackBtn').addEventListener('click', function () { $('ErrorTwo').textContent = ''; showStep(1); });

  $('StepTwo').addEventListener('submit', function (e) {
    e.preventDefault();
    var ids = ['Username', 'Password', 'Confirm'];
    var username = $('Username').value.trim(), pw = $('Password').value, confirm = $('Confirm').value;
    var min = S.minPasswordLength || 8, err = null, bad = [];
    if (username.length < 2 || username.length > 64) { err = 'Usernames need to be between 2 and 64 characters.'; bad = ['Username']; }
    else if (!/^(?!\s)[\p{L}\p{N}_ \-'.@+]+(?<!\s)$/u.test(username)) { err = 'Usernames can use letters, numbers, spaces and - \' . _ @ + (no spaces at the start or end).'; bad = ['Username']; }
    else if (pw.length < min) { err = 'Your password needs at least ' + min + ' characters.'; bad = ['Password']; }
    else if (pw !== confirm) { err = 'The two passwords don\'t match.'; bad = ['Confirm']; }
    else if (pw.toLowerCase() === username.toLowerCase()) { err = 'Your password can\'t be the same as your username.'; bad = ['Password']; }
    mark(ids, bad);
    if (err) { $('ErrorTwo').textContent = err; $(bad[0]).focus(); return; }
    if (captcha.key && !captcha.token) { $('ErrorTwo').textContent = 'Please complete the "I\'m not a robot" check.'; return; }
    $('ErrorTwo').textContent = '';

    var btn = $('SubmitBtn');
    btn.disabled = true;
    btn.textContent = 'Sending…';
    fetch('Requests', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        firstName: details.firstName, lastName: details.lastName, email: details.email,
        username: username, password: pw, confirmPassword: confirm, website: $('Website').value,
        captchaToken: captcha.token
      })
    }).then(function (r) {
      return r.json().catch(function () { return {}; }).then(function (body) { return { ok: r.ok, body: body }; });
    }).then(function (res) {
      if (res.ok) {
        $('StepTwo').classList.add('ar-hidden');
        $('Steps').classList.add('ar-hidden');
        $('Intro').classList.add('ar-hidden');
        $('DoneName').textContent = details.firstName;
        $('DoneEmail').textContent = S.emailsDecision ? ' and email you at ' + details.email + ' when it\'s decided' : '';
        if (!(S.welcomeEnabled && S.welcomeAfterRequest)) $('WelcomeLink').parentNode.classList.add('ar-hidden');
        $('Done').classList.remove('ar-hidden');
        return;
      }
      resetCaptcha(); // tokens are single-use
      var b = res.body || {};
      var msg = b.error || b.Error || 'Something went wrong. Please try again.';
      var field = b.field || b.Field;
      if (field === 'name' || field === 'email') {
        showStep(1);
        $('ErrorOne').textContent = msg;
        mark(['FirstName', 'LastName', 'Email'], [field === 'email' ? 'Email' : 'FirstName']);
      } else {
        $('ErrorTwo').textContent = msg;
        if (field === 'username') { mark(ids, ['Username']); $('Username').focus(); }
        if (field === 'password') { mark(ids, ['Password']); $('Password').focus(); }
      }
    }).catch(function () {
      resetCaptcha();
      $('ErrorTwo').textContent = 'Couldn\'t reach the server. Please try again.';
    }).then(function () {
      btn.disabled = false;
      btn.textContent = 'Send request';
    });
  });
})();
