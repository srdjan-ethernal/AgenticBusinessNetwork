/* API access (live mode): #access. API keys (shown once), webhooks, and how to connect an AI assistant over MCP.
   When you act as a company page, the keys and webhooks belong to the page. */
(function (A) {
  const esc = A.esc, I = A.icon;
  let keys = null, hooks = null, events = {};
  const call = function (m, u, b) { return A.Live.call(m, u, b); };
  const SCOPE = { send: 'Search and send', full: 'Full access' };
  const when = function (iso) { return iso ? A.Posts.when(iso) : 'never'; };

  function keysHtml() {
    if (!keys) return '<p class="muted small">Loading…</p>';
    return (keys.length ? keys.map(function (k) {
      return '<div class="setrow"><div class="setrow__t"><b>' + esc(k.name) + ' <span class="tag">' + esc(SCOPE[k.scope] || k.scope) + '</span></b><span><span class="mono">' + esc(k.prefix) + '…</span> · made ' + when(k.createdAt) + ' · last used ' + when(k.lastUsedAt) + '</span></div><button class="btn btn--danger btn--sm" data-act="ak-revoke" data-id="' + k.id + '" data-n="' + esc(k.name) + '">Revoke</button></div>';
    }).join('') : '<p class="muted small">No keys yet.</p>') +
      '<form class="ak-new" data-sub="ak-new"><div class="field grow"><label class="label" for="ak-name">Name</label><input class="input" id="ak-name" maxlength="60" placeholder="What will use it, e.g. CRM" autocomplete="off"></div>' +
      '<div class="field"><label class="label" for="ak-scope">It may</label><select class="select" id="ak-scope"><option value="send">Search and send</option><option value="full">Also read and answer (full access)</option></select></div>' +
      '<button class="btn btn--primary" type="submit">Create a key</button></form>';
  }
  function hooksHtml() {
    if (!hooks) return '<p class="muted small">Loading…</p>';
    return (hooks.length ? hooks.map(function (w) {
      const state = !w.active ? '<span class="tag" style="color:var(--bad)">Switched off after failures</span>' : w.lastAt ? '<span class="tag">Last answer ' + (w.lastStatus || 'none') + '</span>' : '';
      return '<div class="setrow"><div class="setrow__t"><b class="ak-url">' + esc(w.url) + ' ' + state + '</b><span>' + w.events.map(esc).join(', ') + (w.lastAt ? ' · ' + when(w.lastAt) : '') + '</span></div><div class="row"><button class="btn btn--secondary btn--sm" data-act="wh-test" data-id="' + w.id + '">' + (w.active ? 'Send a test' : 'Test and switch on') + '</button><button class="btn btn--danger btn--sm" data-act="wh-rm" data-id="' + w.id + '">Remove</button></div></div>';
    }).join('') : '<p class="muted small">No webhooks yet.</p>') +
      '<form class="stack-12" data-sub="wh-new" style="margin-top:12px"><div class="field"><label class="label" for="wh-url">Address</label><input class="input" id="wh-url" type="url" placeholder="https://example.com/knockero" autocomplete="off"></div>' +
      '<div class="stack-4">' + Object.keys(events).map(function (e) { return '<label class="check small" for="wh-' + esc(e) + '"><input type="checkbox" id="wh-' + esc(e) + '" name="ev" value="' + esc(e) + '" checked><span><span class="mono">' + esc(e) + '</span> · ' + esc(events[e]) + '</span></label>'; }).join('') + '</div>' +
      '<div><button class="btn btn--primary" type="submit">Add a webhook</button></div></form>';
  }
  function paint() {
    const k = document.getElementById('ak-box'), w = document.getElementById('wh-box');
    if (k) k.innerHTML = keysHtml();
    if (w) w.innerHTML = hooksHtml();
  }
  function load() {
    return Promise.all([call('GET', 'api/keys'), call('GET', 'api/webhooks')]).then(function (r) {
      keys = r[0]; hooks = r[1].webhooks; events = r[1].events; paint();
    }, function (e) { A.toast(esc(e.message), 'warn'); });
  }
  function once(title, text, secret, more) {
    A.modal({
      title: title,
      body: '<p>' + text + '</p><div class="addr"><span>' + esc(secret) + '</span><button class="iconbtn" data-act="copy" data-text="' + esc(secret) + '" data-msg="Copied." aria-label="Copy">' + I('copy', 'ico-16') + '</button></div>' +
        '<div class="note note--warn">' + I('lock') + '<div class="small">Copy it now: it is not shown again. Keep it like a password, and never put it in a web page or a public repository.</div></div>' + (more || ''),
      foot: '<button class="btn btn--primary" data-act="modal-close">Done</button>',
    });
  }

  A.view('access', {
    render: function () {
      const me = A.P(A.me), origin = A.live ? location.origin : 'https://knockero.com';
      if (!A.live) return '<div class="page"><div class="card pad-24 stack-12" style="max-width:820px;margin-inline:auto"><h1 class="t24">API access</h1><p class="muted">Keys and webhooks work on the live network, not in this demo.</p><div><a class="btn btn--secondary" href="#developers">Read the API docs</a></div></div></div>';
      keys = null; hooks = null;
      const cmd = 'claude mcp add --transport http knockero ' + origin + '/mcp --header "Authorization: Bearer YOUR_KEY"';
      return '<div class="page"><div class="stack-16" style="max-width:820px;margin-inline:auto">' +
        '<div class="stack-4"><h1 class="ct-h1">API access</h1><p class="muted">Let your programs and AI assistants find people, write, read your inbox and answer. They act as <b>' + esc(me.name) + '</b>' + (me.kind === 'company' ? ', the company page' : '') + '. <a class="link" href="#developers">Read the docs</a></p></div>' +
        '<section class="card sec"><div class="sec__h"><h2>Keys</h2></div><p class="small muted" style="margin-bottom:8px">A key with “Search and send” can find people and write to them, but can’t read your inbox or messages.</p><div id="ak-box">' + keysHtml() + '</div></section>' +
        '<section class="card sec"><div class="sec__h"><h2>Connect an AI assistant</h2></div><p class="small muted">Knockero is an MCP server, so an assistant can search, write, read your Agent Inbox and answer for you. Make a key above, then add this address to an assistant that can send a key in a header.</p>' +
          '<div class="addr" style="margin-top:10px"><span>' + esc(origin) + '/mcp</span><button class="iconbtn" data-act="copy" data-text="' + esc(origin) + '/mcp" data-msg="Address copied." aria-label="Copy the MCP address">' + I('copy', 'ico-16') + '</button></div>' +
          '<p class="small muted" style="margin-top:12px">For example, in Claude Code:</p><pre class="code" style="margin-top:6px">' + esc(cmd) + '</pre>' +
          '<p class="small muted" style="margin-top:10px">With a full-access key the assistant can accept, decline and write in your name. Give it “Search and send” if it should only reach out.</p></section>' +
        '<section class="card sec"><div class="sec__h"><h2>Webhooks</h2></div><p class="small muted" style="margin-bottom:8px">We call your address when something happens, signed so you can check it is us.</p><div id="wh-box">' + hooksHtml() + '</div></section>' +
        '</div></div>';
    },
    mount: function () { if (A.live) load(); },
  });

  A.sub['ak-new'] = function (f) {
    const name = document.getElementById('ak-name'), btn = f.querySelector('button');
    if (!name.value.trim()) { name.focus(); A.toast('Give the key a name first.', 'warn'); return; }
    btn.disabled = true;
    call('POST', 'api/keys', { name: name.value, scope: document.getElementById('ak-scope').value }).then(function (k) {
      load();
      once('Your new key', 'This is the key “' + esc(k.name) + '”.', k.key);
    }, function (e) { btn.disabled = false; A.toast(esc(e.message), 'warn'); });
  };
  A.act['ak-revoke'] = function (el) {
    A.modal({
      title: 'Revoke this key?',
      body: '<p>Everything that uses “' + esc(el.dataset.n) + '” stops working at once. This can’t be undone.</p>',
      foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--danger" data-act="ak-revoke-yes" data-id="' + esc(el.dataset.id) + '">Revoke</button>',
    });
  };
  A.act['ak-revoke-yes'] = function (el) {
    el.disabled = true;
    call('DELETE', 'api/keys/' + el.dataset.id).then(function () { A.closeModal(); load(); A.toast('Key revoked.', 'info'); }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };
  A.sub['wh-new'] = function (f) {
    const url = document.getElementById('wh-url'), btn = f.querySelector('button');
    const picked = [].slice.call(f.querySelectorAll('input[name=ev]:checked')).map(function (x) { return x.value; });
    if (!url.value.trim()) { url.focus(); A.toast('Enter the address we should call.', 'warn'); return; }
    if (!picked.length) { A.toast('Choose at least one event.', 'warn'); return; }
    btn.disabled = true;
    call('POST', 'api/webhooks', { url: url.value.trim(), events: picked }).then(function (w) {
      load();
      once('Signing secret', 'Use it to check the <span class="mono">Knockero-Signature</span> header of every call.', w.secret, '<p class="small"><a class="link" href="#developers.webhooks">How to check the signature</a></p>');
    }, function (e) { btn.disabled = false; A.toast(esc(e.message), 'warn'); });
  };
  A.act['wh-test'] = function (el) {
    el.disabled = true;
    call('POST', 'api/webhooks/' + el.dataset.id + '/test').then(function () { A.toast('Test sent. The result shows here in a few seconds.', 'info'); setTimeout(load, 4000); }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };
  A.act['wh-rm'] = function (el) {
    el.disabled = true;
    call('DELETE', 'api/webhooks/' + el.dataset.id).then(function () { load(); A.toast('Webhook removed.', 'info'); }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };
})(window.ABN);
