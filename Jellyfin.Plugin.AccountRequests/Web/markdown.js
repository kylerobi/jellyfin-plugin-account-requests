/* Small Markdown renderer for the welcome guide, shared by the public pages and the dashboard preview.
   Input is escaped first, so the guide can't inject HTML or scripts. Extras:
   [[button:Text|https://url]]  a button,  ||| ... |||  a boxed section,  {serverUrl} {serverName} {seerrUrl} placeholders. */
(function (root) {
  'use strict';

  function esc(s) {
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
  }

  function safeUrl(u) {
    u = u.replace(/&amp;/g, '&').trim();
    if (/^(https?:|mailto:|\/|#|\.)/i.test(u) || !/^[a-z][a-z0-9+.-]*:/i.test(u)) return esc(u);
    return '#';
  }

  function inline(s) {
    var codes = [];
    s = s.replace(/`([^`]+)`/g, function (_, c) { codes.push(c); return '\u0000' + (codes.length - 1) + '\u0000'; });
    s = s.replace(/\[\[button:([^|\]]+)\|([^\]]+)\]\]/g, function (_, t, u) {
      return '<a class="ar-btn" href="' + safeUrl(u) + '" target="_blank" rel="noopener">' + t.trim() + '</a>';
    });
    s = s.replace(/!\[([^\]]*)\]\(([^)\s]+)(?:\s+&quot;[^&]*&quot;)?\)/g, function (_, a, u) { return '<img alt="' + a + '" src="' + safeUrl(u) + '">'; });
    s = s.replace(/\[([^\]]+)\]\(([^)\s]+)(?:\s+&quot;[^&]*&quot;)?\)/g, function (_, t, u) {
      return '<a href="' + safeUrl(u) + '" target="_blank" rel="noopener">' + t + '</a>';
    });
    s = s.replace(/(^|[\s(])(https?:\/\/[^\s<)]+)/g, function (_, p, u) { return p + '<a href="' + safeUrl(u) + '" target="_blank" rel="noopener">' + u + '</a>'; });
    s = s.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>').replace(/__([^_]+)__/g, '<strong>$1</strong>');
    s = s.replace(/(^|[^*\w])\*([^*\s][^*]*)\*/g, '$1<em>$2</em>').replace(/(^|[^_\w])_([^_\s][^_]*)_(?!\w)/g, '$1<em>$2</em>');
    s = s.replace(/~~([^~]+)~~/g, '<del>$1</del>');
    return s.replace(/\u0000(\d+)\u0000/g, function (_, i) { return '<code>' + codes[+i] + '</code>'; });
  }

  function fill(text, vars) {
    return String(text || '').replace(/\{(serverUrl|serverName|seerrUrl|welcomeUrl)\}/g, function (m, k) {
      return vars && vars[k] != null ? vars[k] : m;
    });
  }

  function render(md, vars) {
    var lines = esc(fill(md, vars)).replace(/\r\n?/g, '\n').split('\n');
    var out = [], para = [], list = null, inBox = false, inCode = false, code = [];

    function flushPara() { if (para.length) { out.push('<p>' + inline(para.join(' ')) + '</p>'); para = []; } }
    function flushList() { if (list) { out.push('<' + list.tag + '>' + list.items.map(function (i) { return '<li>' + inline(i) + '</li>'; }).join('') + '</' + list.tag + '>'); list = null; } }
    function flush() { flushPara(); flushList(); }

    for (var i = 0; i < lines.length; i++) {
      var line = lines[i], m;
      if (/^\s*```/.test(line)) {
        if (inCode) { out.push('<pre><code>' + code.join('\n') + '</code></pre>'); code = []; inCode = false; }
        else { flush(); inCode = true; }
        continue;
      }
      if (inCode) { code.push(line); continue; }
      if (/^\s*\|\|\|\s*$/.test(line)) { flush(); out.push(inBox ? '</div>' : '<div class="ar-box">'); inBox = !inBox; continue; }
      if (!line.trim()) { flush(); continue; }
      if ((m = /^(#{1,6})\s+(.*)$/.exec(line))) { flush(); var n = Math.min(m[1].length + 1, 6); out.push('<h' + n + '>' + inline(m[2].replace(/\s+#+\s*$/, '')) + '</h' + n + '>'); continue; }
      if (/^\s*([-*_])(\s*\1){2,}\s*$/.test(line)) { flush(); out.push('<hr>'); continue; }
      if ((m = /^&gt;\s?(.*)$/.exec(line))) { flush(); out.push('<blockquote>' + inline(m[1]) + '</blockquote>'); continue; }
      if ((m = /^\s*[-*+]\s+(.*)$/.exec(line)) || (m = /^\s*\d+[.)]\s+(.*)$/.exec(line))) {
        var tag = /^\s*\d/.test(line) ? 'ol' : 'ul';
        flushPara();
        if (list && list.tag !== tag) flushList();
        if (!list) list = { tag: tag, items: [] };
        list.items.push(m[1]);
        continue;
      }
      if (list && /^\s{2,}\S/.test(line)) { list.items[list.items.length - 1] += ' ' + line.trim(); continue; }
      flushList();
      para.push(line.trim());
    }
    if (inCode) out.push('<pre><code>' + code.join('\n') + '</code></pre>');
    flush();
    if (inBox) out.push('</div>');
    return out.join('\n');
  }

  /* Turns a Wizarr wizard export (Settings → Wizard → Export) into welcome steps. */
  function convertWizarr(data) {
    if (typeof data === 'string') data = JSON.parse(data);
    var steps = [];
    if (data && data.bundle && Array.isArray(data.bundle.steps)) steps = data.bundle.steps.slice();
    else if (data && Array.isArray(data.steps)) steps = data.steps.slice();
    else if (Array.isArray(data)) steps = data.slice();
    else throw new Error('This doesn\'t look like a Wizarr wizard export (no "steps" found).');

    var jf = steps.filter(function (s) { return !s.server_type || /jellyfin/i.test(s.server_type); });
    if (jf.length) steps = jf;
    steps.sort(function (a, b) {
      var ca = a.category === 'pre_invite' ? 0 : 1, cb = b.category === 'pre_invite' ? 0 : 1;
      return ca - cb || (a.position || 0) - (b.position || 0);
    });

    return steps.map(function (s) {
      var md = String(s.markdown || '');
      var title = s.title || '';
      var fm = /^---\s*\n([\s\S]*?)\n---\s*\n?/.exec(md);
      if (fm) {
        var t = /^title:\s*(.*)$/m.exec(fm[1]);
        if (t && !title) title = t[1].replace(/^["']|["']$/g, '');
        md = md.slice(fm[0].length);
      }
      return { Title: wizarrText(title).trim(), Markdown: wizarrText(md).trim() };
    }).filter(function (s) { return s.Title || s.Markdown; });
  }

  function unq(s) { return s.replace(/\\(['"])/g, '$1'); }

  function wizarrText(s) {
    s = String(s || '');
    // {{ widget:button url="..." text=_("...") }}  and  text="..."
    s = s.replace(/\{\{\s*widget:button\s+([^}]*)\}\}/g, function (_, args) {
      var url = /url\s*=\s*"([^"]*)"|url\s*=\s*'([^']*)'/.exec(args);
      var text = /text\s*=\s*_?\(\s*"((?:[^"\\]|\\.)*)"\s*\)|text\s*=\s*_?\(\s*'((?:[^'\\]|\\.)*)'\s*\)|text\s*=\s*"((?:[^"\\]|\\.)*)"|text\s*=\s*'((?:[^'\\]|\\.)*)'/.exec(args);
      var u = url ? (url[1] || url[2]) : '{serverUrl}';
      if (u === 'external_url' || u === 'server_url') u = '{serverUrl}';
      var t = text ? unq(text[1] || text[2] || text[3] || text[4]) : 'Open';
      return '[[button:' + t + '|' + u + ']]';
    });
    // {{ _('text') }}  /  {{ _("text") }}
    s = s.replace(/\{\{\s*_\(\s*'((?:[^'\\]|\\.)*)'\s*\)\s*\}\}/g, function (_, t) { return unq(t); });
    s = s.replace(/\{\{\s*_\(\s*"((?:[^"\\]|\\.)*)"\s*\)\s*\}\}/g, function (_, t) { return unq(t); });
    // {{ "text" | button(url) }} (older Wizarr)
    s = s.replace(/\{\{\s*["']([^"']+)["']\s*\|\s*button\(\s*([^)]*)\)\s*\}\}/g, function (_, t, u) {
      u = u.replace(/^["']|["']$/g, '');
      if (/external_url|server_url/.test(u)) u = '{serverUrl}';
      return '[[button:' + t + '|' + u + ']]';
    });
    s = s.replace(/\{\{\s*(settings\.)?(external_url|server_url)\s*\}\}/g, '{serverUrl}');
    s = s.replace(/\{\{\s*(settings\.)?(server_name)\s*\}\}/g, '{serverName}');
    s = s.replace(/\{\{\s*(settings\.)?(overseerr_url|jellyseerr_url|seerr_url|request_url)\s*\}\}/g, '{seerrUrl}');
    s = s.replace(/\{%[\s\S]*?%\}/g, '').replace(/\{\{[\s\S]*?\}\}/g, '');
    return s;
  }

  root.AccountRequestsMarkdown = { render: render, convertWizarr: convertWizarr, escape: esc };
})(typeof window !== 'undefined' ? window : this);
