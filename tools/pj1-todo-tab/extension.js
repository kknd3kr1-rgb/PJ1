// PJ1 할 일 탭 — 작업 폴더의 docs/TODO.md 를 오른쪽 사이드바에 보여 준다.
// 항목에 마우스를 올리면 ✕ 로 삭제할 수 있다 (확인 후 docs/TODO.md 에서 그 줄을 지움).
// PJ1 작업 폴더(CLAUDE.md 첫 줄이 "# PJ1")가 열린 창에서만 동작하고, 다른 프로젝트 파일은 읽지 않는다.
const vscode = require('vscode')
const fs = require('fs')
const path = require('path')

const TODO_REL = path.join('docs', 'TODO.md')

/** 이 창에서 PJ1 작업 폴더를 찾는다. 없으면 null. */
function findPj1Root() {
  for (const folder of vscode.workspace.workspaceFolders || []) {
    const root = folder.uri.fsPath
    try {
      const claude = fs.readFileSync(path.join(root, 'CLAUDE.md'), 'utf8')
      if (/^#\s*PJ1\b/.test(claude.trimStart()) && fs.existsSync(path.join(root, TODO_REL))) return root
    } catch { /* CLAUDE.md 없음 */ }
  }
  return null
}

/** TODO.md → [{ title, items: [{ text, done, line }] }] (## 제목과 - 항목만) */
function parseTodo(text) {
  const sections = []
  text.split(/\r?\n/).forEach((line, i) => {
    const h = line.match(/^##\s+(.*)/)
    const b = line.match(/^\s*[-*]\s+(?:\[( |x|X)\]\s+)?(.*)/)
    if (h) sections.push({ title: h[1].trim(), items: [] })
    else if (b && sections.length) {
      sections[sections.length - 1].items.push({ text: b[2].trim(), done: (b[1] || '').toLowerCase() === 'x', line: i })
    }
  })
  return sections
}

const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c])
// 마크다운 링크·강조는 글자만 남긴다
const plain = s => s.replace(/\[([^\]]*)\]\([^)]*\)/g, '$1').replace(/\*\*([^*]*)\*\*/g, '$1').replace(/`([^`]*)`/g, '$1')

class TodoView {
  constructor(root) {
    this.root = root
    this.file = path.join(root, TODO_REL)
    this.view = null
  }

  resolveWebviewView(view) {
    this.view = view
    view.webview.options = { enableScripts: true }
    view.webview.onDidReceiveMessage(m => {
      if (m.type === 'open') this.openAt(m.line)
      else if (m.type === 'delete') this.deleteAt(m.line, m.text)
    })
    this.render()
  }

  openAt(line) {
    vscode.window.showTextDocument(vscode.Uri.file(this.file), {
      selection: new vscode.Range(line || 0, 0, line || 0, 0),
      preview: false,
    })
  }

  /** 항목 한 줄을 지운다. 확인을 받고, 그 사이 파일이 바뀌어 줄 내용이 다르면 지우지 않는다. */
  async deleteAt(line, text) {
    const answer = await vscode.window.showWarningMessage(
      `이 할 일을 삭제할까요?\n\n${plain(text)}`, { modal: true }, '삭제')
    if (answer !== '삭제') return
    let lines
    try { lines = fs.readFileSync(this.file, 'utf8').split(/\r?\n/) } catch { return }
    const b = (lines[line] || '').match(/^\s*[-*]\s+(?:\[( |x|X)\]\s+)?(.*)/)
    if (!b || b[2].trim() !== text) {
      vscode.window.showErrorMessage('할 일 목록이 그 사이에 바뀌었습니다. 새로 고친 뒤 다시 시도해 주세요.')
      this.render()
      return
    }
    lines.splice(line, 1)
    fs.writeFileSync(this.file, lines.join('\n'), 'utf8')
    this.render()
  }

  render() {
    if (!this.view) return
    let sections = []
    try { sections = parseTodo(fs.readFileSync(this.file, 'utf8')) } catch { /* 파일 없음 */ }
    // 완료 항목은 보이지 않게 한다 (완료 섹션과 체크된 항목 숨김)
    sections = sections
      .filter(s => !s.title.startsWith('완료'))
      .map(s => ({ ...s, items: s.items.filter(i => !i.done) }))
    const body = sections.length
      ? sections.map(s => {
          const open = s.items.filter(i => !i.done).length
          const items = s.items.length
            ? s.items.map(i => `<li class="${i.done ? 'done' : ''}" data-line="${i.line}" data-text="${esc(i.text)}">`
                + `<span class="box">${i.done ? '☑' : '☐'}</span><span class="text">${esc(plain(i.text))}</span>`
                + `<button class="del" title="삭제">✕</button></li>`).join('')
            : '<li class="muted">없음</li>'
          const collapsed = s.title.startsWith('완료') ? ' closed' : ''
          return `<details${collapsed ? '' : ' open'}><summary>${esc(s.title)} <span class="count">${open}</span></summary><ul>${items}</ul></details>`
        }).join('')
      : '<div class="muted">docs/TODO.md 가 비어 있습니다.</div>'

    this.view.webview.html = `<!DOCTYPE html><html><head><meta charset="utf-8">
<style>
  body { font-family: var(--vscode-font-family); font-size: var(--vscode-font-size); color: var(--vscode-foreground); padding: 4px 8px; }
  summary { font-weight: 600; cursor: pointer; margin: 8px 0 4px; }
  .count { font-weight: normal; opacity: .6; margin-left: 4px; }
  ul { list-style: none; margin: 0; padding: 0 0 0 4px; }
  li { display: flex; gap: 6px; padding: 3px 4px; border-radius: 3px; cursor: pointer; line-height: 1.4; }
  li:hover { background: var(--vscode-list-hoverBackground); }
  li.done { opacity: .55; text-decoration: line-through; }
  .box { flex: none; }
  .text { flex: 1; }
  .del { flex: none; visibility: hidden; border: none; background: none; color: var(--vscode-errorForeground); cursor: pointer; padding: 0 2px; }
  li:hover .del { visibility: visible; }
  .muted { opacity: .6; cursor: default; }
</style></head><body>${body}
<script>
  const vscode = acquireVsCodeApi();
  document.querySelectorAll('li[data-line]').forEach(li => {
    li.addEventListener('click', () => vscode.postMessage({ type: 'open', line: Number(li.dataset.line) }));
    li.querySelector('.del').addEventListener('click', e => {
      e.stopPropagation();
      vscode.postMessage({ type: 'delete', line: Number(li.dataset.line), text: li.dataset.text });
    });
  });
</script></body></html>`
  }
}

function activate(context) {
  const root = findPj1Root()
  vscode.commands.executeCommand('setContext', 'pj1Todo.active', !!root)
  if (!root) return

  const provider = new TodoView(root)
  context.subscriptions.push(
    vscode.window.registerWebviewViewProvider('pj1Todo.view', provider),
    vscode.commands.registerCommand('pj1Todo.refresh', () => provider.render()),
    vscode.commands.registerCommand('pj1Todo.open', () => provider.openAt(0)),
  )

  // 파일이 바뀌면 (Claude 가 갱신하면) 바로 다시 그린다
  const watcher = vscode.workspace.createFileSystemWatcher(new vscode.RelativePattern(root, 'docs/TODO.md'))
  watcher.onDidChange(() => provider.render())
  watcher.onDidCreate(() => provider.render())
  context.subscriptions.push(watcher)
}

function deactivate() {}

module.exports = { activate, deactivate }
