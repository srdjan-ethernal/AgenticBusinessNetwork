/* Jobs: #jobs (search, my applications), #job.{id} (public posting, apply, and the company's applicants),
   and the Jobs tab on company pages. Live mode only. */
(function (A) {
  const esc = A.esc, I = A.icon, L = A.Live;
  const call = function (m, u, b) { return L.call(m, u, b); };
  const MODE = { onsite: 'On-site', hybrid: 'Hybrid', remote: 'Remote' };
  const TYPE = { 'full-time': 'Full-time', 'part-time': 'Part-time', contract: 'Contract', temporary: 'Temporary', internship: 'Internship' };
  const MINE = { 'in-review': 'In review', 'in-review-closed': 'Job closed', interview: 'They want to talk', hired: 'You got the job', rejected: 'Not selected' };
  const STATUS = [['new', 'New'], ['shortlisted', 'Shortlisted'], ['interview', 'Interview'], ['hired', 'Hired'], ['rejected', 'Rejected']];
  const RESULT = { met: ['Yes', 'check', 'jm-met'], claimed: ['Says yes, gives no example', 'check', 'jm-part'], partly: ['Partly', 'check', 'jm-part'], no: ['No', 'x', 'jm-no'] };
  let q = '', mode = '', type = '', list = null, more = false, mine = null, seq = 0, timer = null;
  const jobs = {}, apps = {};   // job id -> posting / applications
  let filter = '';

  function opts(map, sel, first) { return (first ? '<option value="">' + first + '</option>' : '') + Object.keys(map).map(function (k) { return '<option value="' + k + '"' + (k === sel ? ' selected' : '') + '>' + map[k] + '</option>'; }).join(''); }
  function facts(j) { return [j.location, MODE[j.mode], TYPE[j.type], j.pay].filter(Boolean).map(esc).join(' · '); }
  function when(x) { return A.Posts.when(x); }

  // ---------- cards and lists ----------
  function card(j, onCompany) {
    const c = j.company;
    return '<a class="card pad job-card" href="#job.' + j.id + '" style="color:var(--fg)">' + (onCompany ? '' : A.avatar(c, 48)) +
      '<div class="grow stack-4" style="min-width:0"><b class="t16">' + esc(j.title) + '</b>' + (onCompany ? '' : '<span class="small">' + esc(c.name) + '</span>') +
      '<span class="small muted">' + facts(j) + '</span><span class="small muted">Posted ' + when(j.at) + (j.applied ? ' · <b class="jm-met">You applied</b>' : '') + '</span></div>' +
      (j.open === false ? '<span class="tag">Closed</span>' : '') +
      (j.applications != null ? '<span class="tag' + (j.fresh ? ' tag--accent' : '') + '">' + A.fmt(j.applications) + (j.applications === 1 ? ' application' : ' applications') + (j.fresh ? ', ' + j.fresh + ' new' : '') + '</span>' : '') + '</a>';
  }
  function listHtml() {
    if (!list) return '<p class="muted">Loading…</p>';
    if (!list.length) return '<div class="card pad stack-12"><p class="muted">' + (q || mode || type ? 'No open jobs match. Try another word or clear the filters.' : 'No open jobs yet. Companies post them from the Jobs tab on their page.') + '</p></div>';
    return '<div class="stack">' + list.map(function (j) { return card(j); }).join('') + '</div>' + (more ? '<div><button class="btn btn--tertiary btn--sm" data-act="jobs-more">Show more jobs</button></div>' : '');
  }
  function mineHtml() {
    if (!mine) return '<p class="muted">Loading…</p>';
    if (!mine.length) return '<div class="card pad"><p class="muted">You haven’t applied for a job yet. <a class="link" href="#jobs">See open jobs</a></p></div>';
    return '<div class="stack">' + mine.map(function (a) {
      return '<a class="card pad job-card" href="#job.' + a.jobId + '" style="color:var(--fg)">' + A.avatar(a.company, 48) + '<div class="grow stack-4" style="min-width:0"><b class="t16">' + esc(a.title) + '</b><span class="small">' + esc(a.company.name) + '</span><span class="small muted">Applied ' + when(a.at) + '</span></div>' + mineTag(a.status) + '</a>';
    }).join('') + '</div>';
  }
  function mineTag(s) { return '<span class="tag' + (s === 'interview' || s === 'hired' ? ' tag--accent' : '') + '">' + MINE[s] + '</span>'; }
  function paintList() { const el = document.getElementById('jobs-body'); if (el && el.dataset.tab === 'all') el.innerHTML = listHtml(); }
  function load(before) {
    const my = ++seq;
    return call('GET', 'api/jobs?q=' + encodeURIComponent(q) + '&mode=' + mode + '&type=' + type + (before ? '&before=' + before : '')).then(function (r) {
      if (my !== seq) return;
      list = before ? list.concat(r) : r; more = r.length >= 30; paintList();
    }, function (e) { if (my === seq) { list = list || []; paintList(); A.toast(esc(e.message), 'warn'); } });
  }
  A.view('jobs', {
    nav: 'jobs',
    render: function (arg) {
      const own = arg === 'mine' && A.S.signedIn;
      if (!A.live) return '<div class="page"><div class="card pad-24 stack-12"><h1 class="t24">Jobs</h1><p class="muted">Jobs are part of the live network.</p></div></div>';
      return '<div class="page"><div class="stack-16" style="max-width:860px;margin-inline:auto"><div class="row between wrap"><div class="stack-4"><h1 class="ct-h1">Jobs</h1><p class="muted">Apply with your profile. People at the company read every application.</p></div>' + postBtn() + '</div>' +
        (A.S.signedIn && !L.actingAs ? '<nav class="tabs card" aria-label="Jobs"><a class="tab' + (own ? '' : ' is-on') + '" href="#jobs">Open jobs</a><a class="tab' + (own ? ' is-on' : '') + '" href="#jobs.mine">My applications</a></nav>' : '') +
        (own ? '' : '<div class="card pad find-bar"><div class="ibsearch grow">' + I('search') + '<input id="jobs-q" type="search" placeholder="Job title, company or city" value="' + esc(q) + '" data-in="jobs-q" aria-label="Search jobs"></div>' +
          '<label class="sr" for="jobs-mode">Workplace</label><select class="select" id="jobs-mode" data-ch="jobs-mode" style="width:auto">' + opts(MODE, mode, 'Any workplace') + '</select><label class="sr" for="jobs-type">Type</label><select class="select" id="jobs-type" data-ch="jobs-type" style="width:auto">' + opts(TYPE, type, 'Any type') + '</select></div>') +
        '<div class="stack" id="jobs-body" data-tab="' + (own ? 'mine' : 'all') + '">' + (own ? mineHtml() : listHtml()) + '</div></div></div>';
    },
    mount: function (arg) {
      if (!A.live) return;
      if (arg === 'mine' && A.S.signedIn) call('GET', 'api/jobs/applications/mine').then(function (r) { mine = r; const el = document.getElementById('jobs-body'); if (el && el.dataset.tab === 'mine') el.innerHTML = mineHtml(); }, function (e) { A.toast(esc(e.message), 'warn'); });
      else load();
    },
  });
  function postBtn() { return A.S.signedIn && L.actingAs ? '<button class="btn btn--primary" data-act="job-new">' + I('plus', 'ico-20') + 'Post a job</button>' : ''; }
  A.inp['jobs-q'] = function (el) { clearTimeout(timer); timer = setTimeout(function () { q = el.value.trim(); load(); }, 250); };
  A.chg['jobs-mode'] = function (el) { mode = el.value; load(); };
  A.chg['jobs-type'] = function (el) { type = el.value; load(); };
  A.act['jobs-more'] = function (el) { el.disabled = true; load(list[list.length - 1].id); };

  // ---------- the Jobs tab on a company page ----------
  A.ui.companyJobs = function (d) {
    const me = A.S.signedIn && A.me === d.id;
    return '<section class="card sec"><div class="sec__h"><h2>Jobs</h2>' + (me ? '<button class="btn btn--primary btn--sm" data-act="job-new">' + I('plus', 'ico-16') + 'Post a job</button>' : d.admin ? '<button class="btn btn--tertiary btn--sm" data-act="co-switch" data-id="' + esc(d.id) + '">Post as ' + esc(d.name) + '</button>' : '') + '</div><div class="stack" id="co-jobs"><p class="muted small">Loading…</p></div></section>';
  };
  A.ui.companyJobsMount = function (d) {
    call('GET', 'api/jobs?company=' + encodeURIComponent(d.id)).then(function (r) {
      const el = document.getElementById('co-jobs');
      if (el) el.innerHTML = r.length ? r.map(function (j) { return card(j, true); }).join('') : '<p class="muted small">' + esc(d.name) + ' has no open jobs right now.' + (A.S.signedIn || d.admin ? '' : ' Follow the page to hear about new ones.') + '</p>';
    }, function (e) { A.toast(esc(e.message), 'warn'); });
  };

  // ---------- posting and editing ----------
  function form(j) {
    const lines = function (l) { return esc((l || []).map(function (r) { return r.text; }).join('\n')); };
    const locked = j && j.applications > 0;
    const lockedNote = locked ? ' readonly aria-describedby="jb-lock"' : '';
    return '<div class="stack-16"><div class="field"><label class="label" for="jb-title">Job title</label><input class="input" id="jb-title" maxlength="100" placeholder="e.g. Hotel receptionist" value="' + esc(j ? j.title : '') + '"></div>' +
      '<div class="grid2"><div class="field"><label class="label" for="jb-mode">Workplace</label><select class="select" id="jb-mode">' + opts(MODE, j ? j.mode : 'onsite') + '</select></div><div class="field"><label class="label" for="jb-loc">Location</label><input class="input" id="jb-loc" maxlength="80" placeholder="City, or leave empty for remote" value="' + esc(j ? j.location : '') + '"></div>' +
      '<div class="field"><label class="label" for="jb-type">Type</label><select class="select" id="jb-type">' + opts(TYPE, j ? j.type : 'full-time') + '</select></div><div class="field"><label class="label" for="jb-pay">Pay <span class="muted">(optional, gets more applications)</span></label><input class="input" id="jb-pay" maxlength="80" placeholder="e.g. 90,000 RSD net per month" value="' + esc(j && j.pay ? j.pay : '') + '"></div></div>' +
      '<div class="field"><label class="label" for="jb-desc">Description</label><textarea class="textarea" id="jb-desc" rows="7" maxlength="6000" placeholder="What the person will do, with whom, working hours, what you offer.">' + esc(j ? j.description : '') + '</textarea></div>' +
      '<div class="field"><label class="label" for="jb-must">Requirements <span class="muted">(one per line, up to 8)</span></label><textarea class="textarea" id="jb-must" rows="4" placeholder="Two years at a front desk&#10;English"' + lockedNote + '>' + lines(j && j.must) + '</textarea></div>' +
      '<div class="field"><label class="label" for="jb-nice">Nice to have <span class="muted">(one per line, up to 8)</span></label><textarea class="textarea" id="jb-nice" rows="2"' + lockedNote + '>' + lines(j && j.nice) + '</textarea></div>' +
      '<p class="small muted" id="jb-lock">' + (locked ? 'People have already applied, so the requirements can’t change.' : 'Applicants answer each line. Your agent compares the answers with their profile and puts the best matches first. Ask only for what the job needs.') + '</p>' +
      (j ? '' : '<label class="check" for="jb-post"><input type="checkbox" id="jb-post" checked> Also post it to your followers</label>') + '<p class="small err" id="jb-err" role="alert" hidden></p></div>';
  }
  A.act['job-new'] = function () {
    A.modal({ title: 'Post a job', wide: true, body: form(null), foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--primary" data-act="job-save">Post job</button>' });
  };
  A.act['job-edit'] = function (el) {
    A.modal({ title: 'Edit job', wide: true, body: form(jobs[el.dataset.id]), foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--primary" data-act="job-save" data-id="' + el.dataset.id + '">Save</button>' });
  };
  A.act['job-save'] = async function (el) {
    const v = function (id) { return document.getElementById('jb-' + id).value; }, split = function (s) { return s.split('\n').map(function (x) { return x.replace(/^\s*[-•*]\s*/, '').trim(); }).filter(Boolean); };
    const id = el.dataset.id, err = document.getElementById('jb-err'), announce = document.getElementById('jb-post');
    const body = { title: v('title'), location: v('loc'), mode: v('mode'), type: v('type'), pay: v('pay'), description: v('desc'), must: split(v('must')), nice: split(v('nice')) };
    el.disabled = true; err.hidden = true;
    try {
      const r = await call(id ? 'PUT' : 'POST', 'api/jobs' + (id ? '/' + id : ''), body);
      if (!id && announce.checked) {
        // The job is already posted; a failed announcement must not look like a failed posting.
        try { await call('POST', 'api/posts', { text: 'We’re hiring: ' + body.title.trim() + '\n' + [body.location.trim(), MODE[body.mode], TYPE[body.type], body.pay.trim()].filter(Boolean).join(' · ') + '\n\n' + location.origin + '/job/' + r.id }); A.Posts.reset(); }
        catch (e) { A.toast('The job is posted, but the post to your followers failed: ' + esc(e.message), 'warn'); }
      }
      A.closeModal();
      if (id) { jobs[id] = r; A.refresh(); } else A.go('job.' + r.id);
      A.toast(id ? 'Saved.' : 'The job is open for 60 days.', 'info');
    } catch (e) { el.disabled = false; err.textContent = e.message; err.hidden = false; err.scrollIntoView({ block: 'nearest' }); }
  };
  ['close', 'reopen'].forEach(function (what) {
    A.act['job-' + what] = function (el) {
      el.disabled = true;
      call('POST', 'api/jobs/' + el.dataset.id + '/' + what).then(function (r) { jobs[el.dataset.id] = r; A.refresh(); A.toast(what === 'close' ? 'The job is closed. Nobody new can apply.' : 'The job is open for another 60 days.', 'info'); },
        function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
    };
  });
  A.act['job-del'] = function (el) {
    A.modal({ title: 'Delete this job?', body: '<p>The job and every application for it are deleted for good. To stop new applications and keep the old ones, close it instead.</p>', foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--danger" data-act="job-del-yes" data-id="' + el.dataset.id + '">Delete</button>' });
  };
  A.act['job-del-yes'] = function (el) {
    const j = jobs[el.dataset.id];
    el.disabled = true;
    call('DELETE', 'api/jobs/' + el.dataset.id).then(function () { A.closeModal(); delete jobs[el.dataset.id]; A.go('company.' + j.company.id + '.jobs'); A.toast('The job is deleted.', 'info'); }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };

  // ---------- one job ----------
  function reqs(title, l) {
    return l.length ? '<div class="stack-4"><h2 class="card__h">' + title + '</h2><ul class="bul">' + l.map(function (r) { return '<li>' + esc(r.text) + '</li>'; }).join('') + '</ul></div>' : '';
  }
  function head(j) {
    const id = j.id, c = j.company, link = location.origin + '/job/' + id;
    const share = '<button class="btn btn--muted" data-act="copy" data-text="' + esc(link) + '" data-msg="Link copied. Anyone can open it, with or without an account.">' + I('link', 'ico-20') + 'Share</button>';
    let btns;
    if (j.admin) btns = '<button class="btn btn--secondary" data-act="job-edit" data-id="' + id + '">' + I('edit', 'ico-20') + 'Edit</button>' + (j.open ? '<button class="btn btn--secondary" data-act="job-close" data-id="' + id + '">Close job</button>' : '<button class="btn btn--primary" data-act="job-reopen" data-id="' + id + '">Open again</button>') + '<button class="btn btn--tertiary" data-act="job-del" data-id="' + id + '">Delete</button>';
    else if (!A.S.signedIn) btns = '<button class="btn btn--primary" data-act="job-signin" data-id="' + id + '">Apply</button>';
    else if (j.mine) btns = '';
    else if (j.canApply) btns = '<button class="btn btn--primary" data-act="job-apply" data-id="' + id + '">Apply</button>';
    else btns = '<button class="btn btn--secondary" data-act="co-back">Switch to your own account to apply</button>';
    return '<section class="card pad-24 stack-16"><div class="row-top" style="gap:14px"><a href="#company.' + esc(c.id) + '">' + A.avatar(c, 56) + '</a><div class="grow stack-4" style="min-width:0"><h1 class="t24">' + esc(j.title) + '</h1><a class="b" href="#company.' + esc(c.id) + '">' + esc(c.name) + '</a><span class="muted">' + facts(j) + '</span><span class="small muted">Posted ' + when(j.at) + (j.open ? '' : ' · <b>Closed</b>') + '</span></div></div>' +
      '<div class="row wrap">' + btns + (j.open ? share : '') + (!j.admin && A.S.signedIn ? A.ui.reportBtn('job', id, 'btn btn--tertiary') : '') + '</div></section>';
  }
  function myCard(j) {
    const m = j.mine;
    if (!m) return '';
    const what = { 'in-review': j.company.name + ' has your application and hasn’t decided yet.', 'in-review-closed': 'The job is closed for new applications. ' + j.company.name + ' hasn’t told you its decision.', interview: j.company.name + ' wants to talk to you.', hired: j.company.name + ' chose you. Congratulations!', rejected: j.company.name + ' went on with other candidates.' }[m.status];
    return '<section class="card pad-24 stack-12"><div class="row between wrap"><h2 class="card__h">Your application</h2>' + mineTag(m.status) + '</div><p>' + esc(what) + '</p>' + (m.note ? '<div class="rawmsg">' + esc(m.note) + '</div>' : '') +
      '<div class="row wrap">' + (m.status === 'interview' || m.status === 'hired' ? '<a class="btn btn--primary btn--sm" href="#messages.' + esc(j.company.id) + '">' + I('chat', 'ico-16') + 'Message ' + esc(j.company.name) + '</a>' : '') + '<button class="btn btn--tertiary btn--sm" data-act="job-withdraw" data-id="' + j.id + '">Withdraw application</button></div><details><summary class="small link">What you wrote</summary><div class="rawmsg" style="margin-top:8px">' + esc(m.letter) + '</div></details></section>';
  }

  // ---------- the company's side ----------
  function matchRow(m) {
    const r = RESULT[m.result] || RESULT.no;
    return '<li class="jm"><span class="' + r[2] + '">' + I(r[1], 'ico-16') + '</span><div><b>' + esc(m.requirement) + '</b>' + (m.must ? '' : ' <span class="muted">(nice to have)</span>') + '<div class="small muted">' + r[0] + (m.inProfile ? ' · mentioned in the profile' : '') + (m.note ? ': “' + esc(m.note) + '”' : '') + '</div></div></li>';
  }
  function appCard(a, j) {
    return '<section class="card pad stack-12" data-app="' + a.id + '"><div class="row-top" style="gap:12px">' + A.avatar(a.by, 48) + '<div class="grow" style="min-width:0"><a class="b" href="#in.' + esc(a.by.id) + '" style="color:var(--fg)">' + esc(a.by.name) + '</a><div class="small muted clamp2">' + esc(a.by.headline) + '</div><div class="small muted">Applied ' + when(a.at) + '</div></div>' +
        (a.score == null ? '' : '<div class="jm-score" title="How the answers and the profile compare with your requirements"><b>' + a.score + '%</b><span class="small muted">match</span></div>') + '</div>' +
      (a.brief ? '<div class="stack-4"><b class="small">Summary by your agent</b><ul class="bul small">' + a.brief.bullets.map(function (b) { return '<li>' + esc(b) + '</li>'; }).join('') + '</ul>' + (a.brief.questions.length ? '<b class="small">Worth asking</b><ul class="bul small">' + a.brief.questions.map(function (b) { return '<li>' + esc(b) + '</li>'; }).join('') + '</ul>' : '') + '</div>' : a.briefPending ? '<p class="small muted">Your agent is writing a summary…</p>' : '') +
      '<div class="rawmsg">' + esc(a.letter) + '</div>' + (a.match.length ? '<ul class="stack">' + a.match.map(matchRow).join('') + '</ul>' : '') +
      (a.note ? '<p class="small muted">You wrote: “' + esc(a.note) + '”</p>' : '') +
      '<div class="row wrap"><label class="sr" for="ja-' + a.id + '">Status of ' + esc(a.by.name) + '</label><select class="select" id="ja-' + a.id + '" data-ch="job-status" data-id="' + a.id + '" data-job="' + j.id + '" style="width:auto">' + STATUS.map(function (s) { return '<option value="' + s[0] + '"' + (s[0] === a.status ? ' selected' : '') + '>' + s[1] + '</option>'; }).join('') + '</select>' +
        (a.status === 'rejected' ? '' : '<button class="btn btn--secondary btn--sm" data-act="job-msg" data-id="' + esc(a.by.id) + '" data-co="' + esc(j.company.id) + '">' + I('chat', 'ico-16') + 'Message</button>') + '</div></section>';
  }
  function appsHtml(j) {
    const l = apps[j.id];
    if (!l) return '<p class="muted">Loading applications…</p>';
    const n = {}; l.forEach(function (a) { n[a.status] = (n[a.status] || 0) + 1; });
    const shown = l.filter(function (a) { return !filter || a.status === filter; });
    return '<div class="row between wrap"><h2 class="card__h">Applications (' + l.length + ')</h2>' + (l.length ? '<div class="row wrap" style="gap:6px">' + [['', 'All']].concat(STATUS).filter(function (s) { return !s[0] || n[s[0]]; }).map(function (s) { return '<button class="pill' + (filter === s[0] ? ' is-on' : '') + '" data-act="job-filter" data-v="' + s[0] + '" data-id="' + j.id + '" aria-pressed="' + (filter === s[0]) + '">' + s[1] + (s[0] ? ' ' + n[s[0]] : '') + '</button>'; }).join('') + '</div>' : '') + '</div>' +
      (l.length ? '<p class="small muted">Best match first. The match only sorts the list: it compares the answers and the profile with your requirements. Nobody is rejected until you decide.</p>' + shown.map(function (a) { return appCard(a, j); }).join('') : '<div class="card pad muted">Nobody has applied yet. Share the link to the job to get the first applications.</div>');
  }
  function paintApps(id) { const el = document.getElementById('job-apps'); if (el && jobs[id]) el.innerHTML = appsHtml(jobs[id]); }
  A.act['job-filter'] = function (el) { filter = el.dataset.v; paintApps(el.dataset.id); };
  const ASK = { interview: ['Invite to talk?', 'They get an email and can write to you in Messages.', 'For example: when, where and with whom.', 'Invite'], hired: ['Mark as hired?', 'They get an email that they got the job.', 'For example: what happens next.', 'Mark as hired'], rejected: ['Reject this application?', 'They get an email. A short reason helps them and costs you a minute.', 'For example: we chose someone with more experience in shifts.', 'Reject'] };
  A.chg['job-status'] = function (el) {
    const v = el.value, id = el.dataset.id, job = el.dataset.job;
    if (!ASK[v]) { decide(job, id, v, null, el); return; }
    paintApps(job);   // back to the old value until it is confirmed
    const t = ASK[v], a = apps[job].filter(function (x) { return x.id === +id; })[0];
    A.modal({
      title: t[0], body: '<div class="stack-12"><p><b>' + esc(a.by.name) + '</b>: ' + t[1].charAt(0).toLowerCase() + t[1].slice(1) + '</p><div class="field"><label class="label" for="jd-note">Message <span class="muted">(optional, they see it)</span></label><textarea class="textarea" id="jd-note" rows="3" maxlength="1000" placeholder="' + esc(t[2]) + '"></textarea></div></div>',
      foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn ' + (v === 'rejected' ? 'btn--danger' : 'btn--primary') + '" data-act="job-decide" data-id="' + id + '" data-job="' + job + '" data-v="' + v + '">' + t[3] + '</button>',
    });
  };
  A.act['job-decide'] = function (el) { decide(el.dataset.job, el.dataset.id, el.dataset.v, document.getElementById('jd-note').value.trim() || null, el); };
  function decide(job, id, status, note, el) {
    el.disabled = true;
    call('PUT', 'api/jobs/applications/' + id, { status: status, note: note }).then(function (r) { A.closeModal(); apps[job] = r; paintApps(job); A.toast('Saved.', 'info'); }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  }
  // Messages to applicants go out from the company, so an admin browsing as themselves is switched first.
  A.act['job-msg'] = function (el) {
    if (L.actingAs === el.dataset.co) A.go('messages.' + el.dataset.id);
    else A.ui.actAs(el.dataset.co, 'messages.' + el.dataset.id);
  };

  // ---------- applying ----------
  A.act['job-signin'] = function (el) { A.afterSignin = 'job.' + el.dataset.id; A.go('join'); A.toast('Join or sign in, then apply with your profile.', 'info'); };
  A.act['job-apply'] = function (el) {
    const j = jobs[el.dataset.id], all = j.must.map(function (r) { return [r, true]; }).concat(j.nice.map(function (r) { return [r, false]; }));
    A.modal({
      title: 'Apply: ' + esc(j.title), wide: true,
      body: '<div class="stack-16"><p class="small muted">' + esc(j.company.name) + ' gets your profile and what you write here. <a class="link" href="#in.' + A.me + '">Check your profile</a> first: experience and skills there support your answers.</p>' +
        all.map(function (x, i) {
          const r = x[0];
          return '<fieldset class="jq"><legend><b>' + esc(r.text) + '</b>' + (x[1] ? '' : ' <span class="muted">(nice to have)</span>') + '</legend><div class="row wrap" style="gap:16px">' + [['yes', 'Yes'], ['partly', 'Partly'], ['no', 'No']].map(function (o) { return '<label class="check" for="jq' + i + o[0] + '"><input type="radio" name="jq' + i + '" id="jq' + i + o[0] + '" value="' + o[0] + '"' + (r.inProfile && o[0] === 'yes' ? ' checked' : '') + '> ' + o[1] + '</label>'; }).join('') + (r.inProfile ? '<span class="small muted">Your profile mentions it</span>' : '') + '</div>' +
            '<label class="sr" for="jn' + i + '">Example for: ' + esc(r.text) + '</label><input class="input" id="jn' + i + '" maxlength="400" placeholder="A short example (optional)"></fieldset>';
        }).join('') +
        '<div class="field"><label class="label" for="ja-letter">Why you?</label><textarea class="textarea" id="ja-letter" rows="5" maxlength="3000" placeholder="A few sentences: what you have done that is closest to this job, and when you could start."></textarea></div>' +
        '<p class="small muted">Fixed rules compare your answers with the requirements to sort the list. People decide, and nobody is rejected automatically. <a class="link" href="#privacy">How we use your data</a></p><p class="small err" id="ja-err" role="alert" hidden></p></div>',
      foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--primary" data-act="job-apply-send" data-id="' + j.id + '" data-n="' + all.length + '">Send application</button>',
    });
  };
  A.act['job-apply-send'] = async function (el) {
    const id = el.dataset.id, err = document.getElementById('ja-err'), answers = [];
    const fail = function (t) { el.disabled = false; err.textContent = t; err.hidden = false; err.scrollIntoView({ block: 'nearest' }); };
    for (let i = 0; i < +el.dataset.n; i++) {
      const r = document.querySelector('input[name="jq' + i + '"]:checked');
      if (!r) { fail('Answer every requirement.'); return; }
      answers.push({ answer: r.value, note: document.getElementById('jn' + i).value });
    }
    el.disabled = true; err.hidden = true;
    try {
      jobs[id] = await call('POST', 'api/jobs/' + id + '/apply', { letter: document.getElementById('ja-letter').value, answers: answers });
      A.closeModal(); A.refresh(); A.toast('Your application is sent. You’ll hear here and by email.', 'info');
    } catch (e) { fail(e.message); }
  };
  A.act['job-withdraw'] = function (el) {
    A.modal({ title: 'Withdraw your application?', body: '<p>It is deleted, also for the company. You can apply again while the job is open.</p>', foot: '<button class="btn btn--tertiary" data-act="modal-close">Keep it</button><button class="btn btn--danger" data-act="job-withdraw-yes" data-id="' + el.dataset.id + '">Withdraw</button>' });
  };
  A.act['job-withdraw-yes'] = function (el) {
    el.disabled = true;
    call('DELETE', 'api/jobs/' + el.dataset.id + '/apply').then(function () { A.closeModal(); delete jobs[el.dataset.id]; A.refresh(); A.toast('Your application is withdrawn.', 'info'); }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };

  // ---------- the page ----------
  function inner(id) {
    const j = jobs[id];
    if (j === undefined) return '<div class="card pad muted">Loading the job…</div>';
    if (j === null) return '<div class="card pad-24 stack-12"><h1 class="t24">This job isn’t open any more</h1><p class="muted">The company closed it or the link is wrong.</p><a class="btn btn--secondary" href="#jobs" style="align-self:flex-start">See open jobs</a></div>';
    return head(j) + myCard(j) + '<section class="card pad-24 stack-16"><div class="stack-4"><h2 class="card__h">About the job</h2><p style="white-space:pre-line">' + esc(j.description) + '</p></div>' + reqs('Requirements', j.must) + reqs('Nice to have', j.nice) + '</section>' + (j.admin ? '<div class="stack-12" id="job-apps">' + appsHtml(j) + '</div>' : '');
  }
  function fetchJob(id) {
    return call('GET', 'api/jobs/' + encodeURIComponent(id)).then(function (j) { jobs[id] = j; }, function (e) { if (e.status === 404) jobs[id] = null; else A.toast(esc(e.message), 'warn'); }).then(function () {
      const el = document.getElementById('job-page');
      if (!el || el.dataset.id !== id) return;
      el.innerHTML = inner(id);
      if (jobs[id] && jobs[id].admin) call('GET', 'api/jobs/' + id + '/applications').then(function (l) { apps[id] = l; paintApps(id); }, function (e) { A.toast(esc(e.message), 'warn'); });
    });
  }
  A.view('job', {
    nav: 'jobs',
    render: function (arg) { return '<div class="page"><div class="stack-16" id="job-page" data-id="' + esc(arg || '') + '" style="max-width:780px;margin-inline:auto">' + (A.live ? inner(arg) : '<div class="card pad muted">Jobs are part of the live network.</div>') + '</div></div>'; },
    mount: function (arg) { if (A.live) { filter = ''; fetchJob(arg || '0'); } },
  });
  /** Signing in, out or switching to a company changes what a job shows. */
  A.JobsReset = function () { [jobs, apps].forEach(function (o) { Object.keys(o).forEach(function (k) { delete o[k]; }); }); list = null; mine = null; };
})(window.ABN);
