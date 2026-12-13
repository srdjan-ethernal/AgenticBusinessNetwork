/* Privacy policy and terms. The text lives in js/legal/*.html; the server also serves it at /privacy and /terms. */
(function (A) {
  const esc = A.esc;
  const cache = {};
  async function text(name) {
    if (cache[name]) return cache[name];
    const res = await fetch('js/legal/' + name + '.html');
    if (!res.ok) throw new Error('missing');
    let h = await res.text(), who = { operator: 'The operator of Knockero', address: '', contact: '', ai: 'an AI provider', aiNote: '', aiProcessor: '' };
    if (A.live) { try { who = await A.Live.call('GET', 'api/legal'); } catch (e) { /* keep the neutral text */ } }
    const mail = esc(who.contact);
    h = h.split('{{operator}}').join(esc(who.operator)).split('{{address}}').join(esc(who.address))
      .split('{{contact}}').join(!who.contact ? 'not published yet' : who.contact.indexOf('@') > 0 ? '<a class="link" href="mailto:' + mail + '">' + mail + '</a>' : mail)
      .split('{{ai}}').join(esc(who.ai)).split('{{aiNote}}').join(esc(who.aiNote)).split('{{aiProcessor}}').join(who.aiProcessor ? '<li>' + esc(who.aiProcessor) + '</li>' : '')
      .split('{{terms}}').join('#terms').split('{{privacy}}').join('#privacy');
    return (cache[name] = h);
  }
  ['privacy', 'terms'].forEach(function (name) {
    A.view(name, {
      render: function () { return '<div class="page"><div class="stack" style="max-width:820px;margin-inline:auto"><article class="card pad-24 legal" id="legal">' + (cache[name] || '<p class="muted">Loading…</p>') + '</article>' + A.ui.appFooter() + '</div></div>'; },
      mount: function () {
        text(name).then(function (h) { const el = document.getElementById('legal'); if (el && A.route.name === name) el.innerHTML = h; },
          function () { const el = document.getElementById('legal'); if (el) el.innerHTML = '<h1>' + (name === 'privacy' ? 'Privacy policy' : 'Terms of use') + '</h1><p class="muted">This text couldn’t be loaded. Try again in a moment.</p>'; });
      },
    });
  });
})(window.ABN);
