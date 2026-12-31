// 运行 node tests/seed.test.mjs。只读仓库自带的公开样本，实验全部在内存中完成。
import { readFileSync } from 'node:fs'
import assert from 'node:assert/strict'

const catalog = JSON.parse(readFileSync(new URL('../knowledge/public.json', import.meta.url), 'utf8'))
assert.ok(Number.isSafeInteger(catalog.version) && catalog.version >= 1)
assert.ok(Array.isArray(catalog.cards))
const cards = new Map()
const titles = new Set()
for (const card of catalog.cards) {
  assert.match(card.id, /^pub-[a-z0-9-]{2,48}$/)
  assert.ok(!cards.has(card.id), '重复编号 ' + card.id)
  assert.ok(!titles.has(card.title), '重复标题 ' + card.title)
  assert.equal(card.checked, true)
  for (const [key, min, max] of [
    ['title', 2, 70], ['when', 2, 320], ['method', 4, 1400],
    ['evidence', 2, 500], ['limit', 2, 320]
  ]) {
    const s = card[key]
    assert.ok(typeof s === 'string' && s.length >= min && s.length <= max, card.id + ' ' + key)
    assert.equal(s.trim(), s)
    assert.doesNotMatch(s, /[\u0000-\u001f\u007f]/)
  }
  assert.ok(Array.isArray(card.tags) && card.tags.length <= 8)
  for (const tag of card.tags) {
    assert.ok(typeof tag === 'string' && tag.trim() === tag && tag.length >= 1 && tag.length <= 24)
  }
  titles.add(card.title)
  cards.set(card.id, card)
}

let passed = 0
async function verify(name, run) {
  const card = cards.get('pub-' + name)
  assert.ok(card, '缺少示例 ' + name)
  await run()
  passed++
  console.log('通过', card.title)
}

await verify('csv-fields', () => {
  const fields = ['红,白', '寄语"好"', '上\n下', '']
  const line = fields.map(s => '"' + s.replaceAll('"', '""') + '"').join(',')
  assert.equal(line, '"红,白","寄语""好""","上\n下",""')
})

await verify('json-bom', () => {
  const input = '{"正文":"前\ufeff后"}'
  const marked = '\ufeff' + input
  const clean = value => value.replace(/^\ufeff/, '')
  assert.throws(() => JSON.parse(marked), SyntaxError)
  assert.equal(clean(input), input)
  assert.equal(JSON.parse(clean(marked)).正文, '前\ufeff后')
})

await verify('leading-zero', () => {
  const keys = ['007', '07', '7']
  assert.equal(new Set(keys).size, 3)
  const result = JSON.parse(JSON.stringify(keys))
  assert.deepEqual(result, keys)
  assert.deepEqual(result.map(x => x.length), [3, 2, 1])
  assert.equal(new Set(keys.map(Number)).size, 1)
})

await verify('line-breaks', () => {
  function lines(text) {
    const parts = text.replace(/\r\n?/g, '\n').split('\n')
    if (!parts.at(-1)) parts.pop()
    return parts
  }
  assert.deepEqual(lines('上\r\n\n中\r下\n'), ['上', '', '中', '下'])
  assert.deepEqual(lines(''), [])
  assert.deepEqual(lines('上\n下'), ['上', '下'])
})

await verify('markdown-fence', () => {
  const source = '\x60\x60\x60text\n文字\n\x60\x60\x60\n\x60\x60\x60\x60'
  const runs = source.match(/\x60+/g) ?? []
  const width = Math.max(3, ...runs.map(s => s.length + 1))
  const fence = '\x60'.repeat(width)
  const wrapped = [fence, source, fence].join('\n')
  assert.equal(width, 5)
  assert.ok(!source.includes(fence))
  assert.equal(wrapped.split('\n').slice(1, -1).join('\n'), source)
})

await verify('calendar-date', () => {
  function valid(input) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(input)) return false
    const [year, month, day] = input.split('-').map(Number)
    const date = new Date(0)
    date.setUTCFullYear(year, month - 1, day)
    return date.getUTCFullYear() === year && date.getUTCMonth() + 1 === month && date.getUTCDate() === day
  }
  const cases = ['2024-02-29', '2023-09-14', '2023-02-29', '2024-04-31', '2024-13-01']
  assert.deepEqual(cases.map(valid), [true, true, false, false, false])
})

await verify('cents', () => {
  function cents(text) {
    if (!/^\d+(?:\.\d{1,2})?$/.test(text)) throw new TypeError('格式错误')
    const [whole, fraction = ''] = text.split('.')
    const value = Number(whole + fraction.padEnd(2, '0'))
    if (!Number.isSafeInteger(value)) throw new RangeError()
    return value
  }
  const total = ['0.10', '0.2', '1'].map(cents).reduce((a, b) => a + b, 0)
  assert.equal(total, 130)
  assert.equal(Math.trunc(total / 100) + '.' + String(total % 100).padStart(2, '0'), '1.30')
  assert.throws(() => cents('1.234'), TypeError)
})

await verify('js-default', () => {
  const inputs = [0, false, '', null, undefined]
  assert.deepEqual(inputs.map(v => v ?? '缺省'), [0, false, '', '缺省', '缺省'])
})

await verify('chapter-sort', () => {
  const titles = ['第 10 章', '第 2 章上', '附录', '第 1 章', '第 2 章下']
  const chapters = titles.map((title, i) => ({
    title, i, n: Number(title.match(/^第\s*(\d+)\s*章/)?.[1] ?? Infinity)
  }))
  chapters.sort((a, b) => a.n - b.n || a.i - b.i)
  assert.deepEqual(chapters.map(c => c.title), ['第 1 章', '第 2 章上', '第 2 章下', '第 10 章', '附录'])
})

await verify('unicode-cut', () => {
  const family = '👨‍👩‍👧'
  const letter = 'e\u0301'
  const text = family + letter + '月'
  const segmenter = new Intl.Segmenter('zh', { granularity: 'grapheme' })
  const pieces = Array.from(segmenter.segment(text), x => x.segment)
  assert.deepEqual(pieces, [family, letter, '月'])
  assert.equal(pieces.slice(0, 2).join(''), family + letter)
})

await verify('search-order', async () => {
  let serial = 0
  let view = ''
  async function query(response) {
    const requested = ++serial
    const result = await response
    if (requested === serial) view = result
  }
  let finishFirst, finishSecond
  const first = query(new Promise(resolve => { finishFirst = resolve }))
  const second = query(new Promise(resolve => { finishSecond = resolve }))
  finishSecond('最新')
  await second
  assert.equal(view, '最新')
  finishFirst('过期')
  await first
  assert.equal(view, '最新')
})

await verify('cache-fallback', () => {
  let active = { version: 1, entries: ['甲'] }
  function update(text) {
    let candidate
    try { candidate = JSON.parse(text) } catch { return false }
    if (candidate?.version !== 1 || !Array.isArray(candidate.entries)) return false
    active = candidate
    return true
  }
  const original = active
  for (const invalid of ['{"version":', '{"version":2,"entries":[]}', '{"version":1}']) {
    assert.equal(update(invalid), false)
    assert.equal(active, original)
  }
  assert.ok(update('{"version":1,"entries":["乙"]}'))
  assert.deepEqual(active.entries, ['乙'])
})

await verify('json-lines', () => {
  const lines = ['{"值":1}', ' ', '{"值":}', '{"值":2}']
  const accepted = [], failed = []
  let blank = 0
  lines.forEach((s, i) => {
    if (!s.trim()) { blank++; return }
    try { accepted.push(JSON.parse(s).值) } catch (e) { failed.push([i + 1, e.name]) }
  })
  assert.deepEqual(accepted, [1, 2])
  assert.deepEqual(failed, [[3, 'SyntaxError']])
  assert.equal(blank, 1)
  assert.equal(accepted.length + blank + failed.length, lines.length)
})

await verify('array-copy', () => {
  const original = [12, 2, 5]
  const sorted = original.slice().sort((a, b) => a - b)
  assert.deepEqual(original, [12, 2, 5])
  assert.deepEqual(sorted, [2, 5, 12])
})

console.log('公共数据格式校验通过，共 ' + cards.size + ' 条。复现实验通过 ' + passed + ' 项。')
