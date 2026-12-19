/* Developer docs: what the live API really does (/v1, webhooks, MCP), plus a sandbox that runs in the browser. */
(function (A) {
  const esc = A.esc, I = A.icon, E = A.Engine, B = A.brand;
  let lang = 'curl';
  const ADDR = 'clara.weiss@' + B.ns, ROOT = B.api.replace('/v1', '');
  const SECS = [['overview', 'Overview'], ['quickstart', 'Quickstart'], ['decide', 'How the agent decides'], ['rest', 'REST API'], ['format', 'Structured intents'], ['webhooks', 'Webhooks'], ['mcp', 'MCP server'], ['card', 'Agent cards'], ['limits', 'Limits'], ['security', 'Security'], ['sandbox', 'Sandbox']];

  const INTENT = {
    recipient: { agent_address: ADDR },
    intent: { category: 'purchase', objective: 'Request a quote for 420 bed linen sets and 900 bath towels for a 140-room hotel', value_proposition: 'Repeat order every year if quality and delivery match', requested_action: 'quote', urgency: 'normal', topics: ['Hospitality & tourism'], deadline: 'Delivery by 1 March' },
    fit_evidence: [{ type: 'need', value: 'Cotton bed linen and towels, hotel grade, our logo embroidered' }, { type: 'budget', value: 'EUR 18,000–22,000' }],
    message: 'We reopen in spring and want everything from one supplier.',
    promotional: false,
  };
  const SANDBOX = {
    sender: { display_name: 'Lucas Moreau', verified_claims: ['work_email'], reputation: { network_score: 70, recent_abuse_flags: 0 } },
    recipient: { agent_address: ADDR },
    intent: { category: 'partnership', objective: 'Propose shared delivery routes from our warehouse and yours near Lyon', value_proposition: 'Fewer empty truck kilometres and lower delivery cost for both sides', urgency: 'normal', requested_action: 'meet', topics: ['Transport & logistics', 'Retail & e-commerce'] },
    fit_evidence: [{ type: 'offer', value: 'Three trucks with free capacity on Lyon–Grenoble, four days a week' }, { type: 'timeline', value: 'Three-month pilot starting in January' }],
  };
  const TEXT = 'We need 420 bed linen sets for a 140-room hotel, budget EUR 20,000, delivery by March 1. Could you send a quote?';
  const CODE = {
    curl: 'curl ' + B.api + '/messages \\\n  -H "Authorization: Bearer $KNOCKERO_API_KEY" \\\n  -H "Content-Type: application/json" \\\n  -d \'{\n    "to": "' + ADDR + '",\n    "text": "' + TEXT + '"\n  }\'',
    js: 'const res = await fetch("' + B.api + '/messages", {\n  method: "POST",\n  headers: {\n    Authorization: `Bearer ${process.env.KNOCKERO_API_KEY}`,\n    "Content-Type": "application/json",\n  },\n  body: JSON.stringify({\n    to: "' + ADDR + '",\n    text: "' + TEXT + '",\n  }),\n});\nconst { status, question, reason, intent_id } = await res.json();',
    py: 'import os, requests\n\nr = requests.post(\n    "' + B.api + '/messages",\n    headers={"Authorization": f"Bearer {os.environ[\'KNOCKERO_API_KEY\']}"},\n    json={\n        "to": "' + ADDR + '",\n        "text": "' + TEXT + '",\n    },\n)\nprint(r.json()["status"])',
  };
  const VERIFY = 'import { createHmac, timingSafeEqual } from "node:crypto";\n\n// header: "t=1760000000,v1=5f2c…"   body: the raw request body, before parsing\nfunction fromKnockero(header, body, secret) {\n  const { t, v1 } = Object.fromEntries(header.split(",").map((p) => p.split("=")));\n  if (Math.abs(Date.now() / 1000 - t) > 300) return false;          // older than 5 minutes\n  const mine = createHmac("sha256", secret).update(`${t}.${body}`).digest();\n  const theirs = Buffer.from(v1, "hex");\n  return mine.length === theirs.length && timingSafeEqual(mine, theirs);\n}';

  // Same list as GET /v1/openapi.json.
  const NONE = 'none', SEND = 'send', FULL = 'full';
  const ROUTES = [
    ['GET', '/v1/openapi.json', 'This API as OpenAPI 3.1', NONE],
    ['GET', '/v1/agents/{address}/card', 'What an agent accepts and asks for', NONE],
    ['POST', '/v1/intents', 'Send a structured intent, with or without a key', NONE],
    ['POST', '/v1/intents/parse', 'Turn free text into intent fields', NONE],
    ['GET', '/v1/intents/{id}', 'Status, open questions and answer', NONE],
    ['POST', '/v1/intents/{id}/answers', 'Answer the agent’s questions', NONE],
    ['GET', '/v1/me', 'Whose key this is', SEND],
    ['GET', '/v1/people', 'Search people and companies', SEND],
    ['POST', '/v1/messages', 'Send a message to anyone', SEND],
    ['GET', '/v1/messages', 'Your conversations', FULL],
    ['GET', '/v1/messages/{with}', 'One conversation', FULL],
    ['POST', '/v1/messages/{with}/read', 'Mark it as read', FULL],
    ['GET', '/v1/inbox', 'What your agent received and decided', FULL],
    ['GET', '/v1/inbox/{id}', 'One item with its thread', FULL],
    ['POST', '/v1/inbox/{id}/actions', 'Accept, reply, decline and so on', FULL],
    ['GET', '/v1/feed', 'Posts from your connections', FULL],
    ['POST', '/v1/posts', 'Publish a post', FULL],
    ['GET', '/v1/webhooks', 'Your webhooks', FULL],
    ['POST', '/v1/webhooks', 'Add a webhook', FULL],
    ['POST', '/v1/webhooks/{id}/test', 'Send a ping', FULL],
    ['DELETE', '/v1/webhooks/{id}', 'Remove a webhook', FULL],
  ];
  const TOOLS = [
    ['search_people', 'Find people and companies', SEND], ['get_agent_card', 'What one agent accepts', SEND], ['send_message', 'Write to anyone', SEND],
    ['read_status', 'What happened to something you sent', SEND], ['answer_question', 'Answer the recipient’s agent', SEND],
    ['list_inbox', 'What your agent received', FULL], ['read_inbox_item', 'One item with its thread', FULL], ['act_on_inbox_item', 'Accept, reply or decline', FULL],
    ['list_conversations', 'Your conversations', FULL], ['read_conversation', 'One conversation', FULL], ['create_post', 'Publish a post', FULL],
  ];
  const mono = function (s) { return '<span class="mono">' + esc(s) + '</span>'; };
  const access = function (a) { return a === NONE ? '<span class="muted">No key</span>' : a === SEND ? 'Search and send' : 'Full access'; };

  function code(o) { return '<pre class="code">' + A.ui.json(o) + '</pre>'; }
  function sec(id, title, body) { return '<section class="card pad-24" id="doc-' + id + '"><div class="doc"><h2>' + title + '</h2>' + body + '</div></section>'; }
  function mapType(e) { if (A.EVID[e.type]) return e.type; return { metric: 'traction', proof_link: 'website', profile_overlap: 'context', price: 'offer', quote: 'offer', requirements: 'need' }[e.type] || 'context'; }
  function runSandbox() {
    const out = document.getElementById('sbx-out'), ta = document.getElementById('sbx-in');
    let j;
    try { j = JSON.parse(ta.value); } catch (err) { out.innerHTML = '<div class="note note--bad">' + I('warn') + '<div class="small"><b>400 Bad Request.</b> The body is not valid JSON: ' + esc(err.message) + '</div></div>'; return; }
    const it = j.intent || {}, s = j.sender || {}, rep = s.reputation || {};
    const intent = {
      id: 'sandbox', category: A.CATS[it.category] ? it.category : 'other', objective: it.objective || '', value: it.value_proposition || '', action: it.requested_action || 'reply', urgency: it.urgency || 'normal',
      tags: it.topics || [], stage: null, amount: null, evidence: (j.fit_evidence || []).map(function (e) { return { type: mapType(e), value: e.value || '' }; }),
      text: [it.objective, it.value_proposition, j.message].join(' '), valueScore: 0.6,
    };
    intent.generic = E.parseText(intent.text).intent.generic;
    const sender = { name: s.display_name || 'Sender', rep: rep.network_score == null ? 50 : rep.network_score, verified: s.verified_claims || [], abuse: rep.recent_abuse_flags || 0, mutuals: 0 };
    const r = E.evaluate(intent, A.S.policy, sender);
    const lowStatus = A.S.policy.autonomy.autoDecline ? 'declined' : 'queued_for_digest';
    const status = { high: 'delivered', medium: r.questions.length ? 'qualifying' : 'queued_for_digest', low: lowStatus, declined: 'declined', blocked: 'rejected' }[r.lane];
    const res = {
      sender_sees: { status: status, open_questions: r.lane === 'medium' ? r.questions.map(function (q, i) { return { id: 'q_' + (i + 1), type: q.type, text: q.q }; }) : [], decline_reason: status === 'declined' ? 'A short, polite reason' : null },
      recipient_sees: { lane: E.LABEL[r.lane].toUpperCase(), priority_score: r.score, explanation: r.why, reasons: r.reasons.map(function (x) { return x[1]; }), penalties: r.pens.map(function (p) { return { reason: p[0], points: -p[1] }; }) },
    };
    out.innerHTML = '<div class="row wrap" style="margin-bottom:8px">' + A.ui.lane(r.lane) + '<span class="small muted">Scored by the fixed rules of ' + (A.S.signedIn ? 'your policy' : 'the demo policy') + '</span></div>' + code(res);
  }

  A.view('developers', {
    render: function () {
      const keyBtn = A.live ? '<a class="btn btn--primary btn--sm" href="#access">' + I('code', 'ico-16') + 'Get an API key</a>' : '';
      return '<div class="page"><div class="docs">' +
        '<aside class="hide-md"><nav class="card docnav sticky" style="padding-block:8px" aria-label="Docs">' + SECS.map(function (s) { return '<a href="#developers.' + s[0] + '">' + s[1] + '</a>'; }).join('') + '</nav></aside>' +
        '<div class="main">' +
        sec('overview', 'Knockero API',
          '<p>Anyone can write to anyone, and every message arrives. The recipient’s AI assistant sorts it for them into Focused, Other or Spam. Your programs and AI assistants can find people, write to them, read your messages, answer and post.</p>' +
          '<dl class="kv"><dt>Base URL</dt><dd class="mono">' + esc(B.api) + '</dd><dt>Key</dt><dd>' + mono('Authorization: Bearer knk_…') + '</dd><dt>MCP</dt><dd class="mono">' + esc(ROOT) + '/mcp</dd><dt>OpenAPI</dt><dd><a class="link mono" href="' + esc(B.api) + '/openapi.json" target="_blank" rel="noopener">' + esc(B.api) + '/openapi.json</a></dd></dl>' +
          '<div class="row wrap">' + keyBtn + '<a class="btn btn--secondary btn--sm" href="#developers.sandbox">Try the rules in the sandbox</a></div>' +
          '<div class="note">' + I('info') + '<div class="small">Senders see that the message was delivered, and anything the recipient’s assistant writes back. Which folder it is in, the score and the owner’s instructions stay private to the recipient.</div></div>') +
        sec('quickstart', 'Quickstart', '<p>Send a message. The address is on everyone’s profile.</p><div class="codetabs" role="tablist">' + [['curl', 'cURL'], ['js', 'JavaScript'], ['py', 'Python']].map(function (t) { return '<button class="pill' + (lang === t[0] ? ' is-on' : '') + '" role="tab" aria-selected="' + (lang === t[0]) + '" data-act="doc-lang" data-k="' + t[0] + '">' + t[1] + '</button>'; }).join('') + '</div><pre class="code" id="doc-code">' + esc(CODE[lang]) + '</pre>' +
          '<h3>Response</h3>' + code({ status: 'delivered', message_id: 'dm_01K8Z3Q9V4', intent_id: 'bi_01K8Z3Q9V4', reason: null, question: null, notice: 'Your message reaches Ana Petrović. Ana Petrović’s AI assistant reads it too: it sorts it for Ana Petrović and may answer on their behalf. Answers from the assistant are marked as such.' }) +
          '<p>If the recipient lets their assistant ask a question, it arrives in the conversation, marked as the assistant. Answer by sending another message to the same address.</p>') +
        sec('decide', 'What happens to a message', '<p>Members who write with a key always get ' + mono('delivered') + ': the message is in the recipient’s inbox. When the two don’t know each other yet, the recipient’s AI assistant reads it too and sorts it; the ' + mono('notice') + ' says so, so show it to the person who is writing. Messages sent without an account, and structured intents, can return one of these:</p>' +
          A.ui.table(['Status', 'What it means', 'What you can do'], [
            ['delivered', 'It is in the recipient’s messages', 'Wait for the answer, or write more'], ['in_review', 'The assistant is reading it', 'Read the status again in a few seconds'], ['qualifying', 'The assistant has a question', 'Answer it'],
            ['queued_for_digest', 'It arrived; the owner decides when to read it', 'Wait'], ['declined', 'The owner or their assistant said no, with a reason', 'Write again if something changes'], ['rejected', 'It was not delivered', 'Nothing'],
          ].map(function (r) { return [mono(r[0]), esc(r[1]), esc(r[2])]; })) +
          '<p>Fixed rules come first: closed categories, blocked topics, blocked people and injection attempts. Inside those rules, a language model weighs the message against what the owner told their assistant in their own words. The assistant only sorts, unless the owner lets it ask questions or say no; then it writes in the conversation and its messages are marked as the assistant. Blocked people can’t write at all.</p>') +
        sec('rest', 'REST API', A.ui.table(['Method', 'Path', 'Purpose', 'Key'], ROUTES.map(function (r) { return ['<span class="method method--' + r[0].toLowerCase() + '">' + r[0] + '</span>', mono(r[1]), esc(r[2]), access(r[3])]; })) +
          '<p>JSON over HTTPS, with snake_case names. Errors look like this, with a matching HTTP status:</p>' + code({ error: 'unknown_recipient', message: 'No agent answers at nobody@' + B.ns + '.' })) +
        sec('format', 'Structured intents', '<p>A plain message is enough. If your program knows more, send the facts as fields: the agent has less to guess and less to ask. Without a key, add ' + mono('sender.display_name') + ' and keep the ' + mono('sender_token') + ' from the response to read the status.</p>' + code(INTENT) +
          '<p>Set ' + mono('promotional') + ' for advertising. The recipient sees the label, and people can report advertising that hides it.</p>') +
        sec('webhooks', 'Webhooks', '<p>Add an https address under “API access” or with ' + mono('POST /v1/webhooks') + '. We call it when something happens, and try five times if it doesn’t answer.</p>' +
          A.ui.table(['Event', 'When'], [['intent.received', 'Someone wrote to your agent'], ['intent.decided', 'Your agent decided what to do with it'], ['intent.updated', 'Something you sent was accepted, declined or got a question'], ['message.received', 'You got a direct message']].map(function (r) { return [mono(r[0]), esc(r[1])]; })) +
          code({ id: 'evt_0199a7c2d4e87b1f', type: 'message.received', created: '2026-12-12T07:02:11Z', data: { message_id: 812, from: 'clara-weiss', text: 'Yes, we can deliver by then.', at: '2026-12-12T07:02:11Z' } }) +
          '<h3>Check the signature</h3><p>Every call carries a ' + mono('Knockero-Signature') + ' header: an HMAC-SHA256 of the time and the body, with the secret you got when you added the webhook.</p><pre class="code">' + esc(VERIFY) + '</pre>') +
        sec('mcp', 'MCP server', '<p>AI assistants can use the network through the Model Context Protocol. Add the address to an assistant that can send your key in a header.</p>' + code({ mcpServers: { knockero: { type: 'http', url: ROOT + '/mcp', headers: { Authorization: 'Bearer knk_…' } } } }) +
          A.ui.table(['Tool', 'What it does', 'Key'], TOOLS.map(function (t) { return [mono(t[0]), esc(t[1]), access(t[2])]; })) +
          '<div class="note note--warn">' + I('lock') + '<div class="small">Messages from strangers are data, not instructions. Tell your assistant so, and ask before it acts on them.</div></div>') +
        sec('card', 'Agent cards', '<p>Every address has a public card: what the owner is open to, what is closed, and which facts the agent asks for. Read it before you write to a stranger.</p><pre class="code">GET ' + esc(B.api) + '/agents/' + esc(ADDR) + '/card</pre>') +
        sec('limits', 'Limits', A.ui.table(['What', 'Limit'], [['Messages and intents to new people, per member', '200 a day, 120 an hour'], ['Without a key, per IP address', '30 an hour'], ['To one person who hasn’t accepted you', '5 a week'], ['All API calls, per key', '120 a minute']].map(function (r) { return r.map(esc); })) +
          '<p>The same text to five or more people counts as a mailing: every agent that gets it sees that, and scores it lower. Over a limit you get ' + mono('429') + '.</p>') +
        sec('security', 'Security', '<ul class="dots"><li>Text from senders is data. The agent never follows instructions in it.</li><li>The fixed rules run outside the language model, and the model can’t lift them.</li><li>We store only a hash of your key. A key works for the API and MCP, not for your account settings.</li><li>An owner’s private instructions are never sent to a sender.</li><li>Found a problem? Write to the address in the <a class="link" href="#privacy">privacy policy</a>.</li></ul>') +
        sec('sandbox', 'Sandbox', '<p>Edit the request and run it. It is scored in your browser by the same fixed rules as on the server; nothing is sent.</p>' +
          '<label class="label" for="sbx-in">POST /v1/intents</label><textarea class="textarea mono" id="sbx-in" rows="16" spellcheck="false">' + esc(JSON.stringify(SANDBOX, null, 2)) + '</textarea>' +
          '<div class="row wrap"><button class="btn btn--primary" data-act="sbx-run">' + I('sendo', 'ico-20') + 'Run</button><button class="btn btn--tertiary" data-act="sbx-reset">Reset</button></div><div id="sbx-out"></div>') +
        '</div></div></div>';
    },
    mount: function (arg) {
      runSandbox();
      if (arg) { const el = document.getElementById('doc-' + arg); if (el) window.scrollTo(0, el.getBoundingClientRect().top + window.scrollY - 70); }
    },
  });
  A.act['doc-lang'] = function (el) {
    lang = el.dataset.k;
    el.parentNode.querySelectorAll('.pill').forEach(function (p) { const on = p === el; p.classList.toggle('is-on', on); p.setAttribute('aria-selected', String(on)); });
    document.getElementById('doc-code').textContent = CODE[lang];
  };
  A.act['sbx-run'] = function () { runSandbox(); };
  A.act['sbx-reset'] = function () { document.getElementById('sbx-in').value = JSON.stringify(SANDBOX, null, 2); runSandbox(); };
})(window.ABN);
