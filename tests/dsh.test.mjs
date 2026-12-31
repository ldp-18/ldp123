import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { inject, register } from '../dsh-plugin/index.js'

const card = Object.freeze({
  title: '示例计算', when: '练习加法', method: '取两个正整数相加',
  evidence: '两个一相加得到二', limit: '仅示例', tags: ['虚构'], checked: true,
})
const hook = {
  hookSpecificOutput: { hookEventName: 'UserPromptSubmit', additionalContext: '虚构参考资料' },
}

function fixture(runner = (cmd) => cmd === 'hook' ? hook : { ok: true, message: '虚构回执' }) {
  const events = {}, calls = [], session = { cwd: 'Z:\\虚构 项目' }, agent = { session }
  let tool
  register({
    on: (name, fn) => { events[name] = fn },
    workingDirectory: { host: s => s.remote, get: s => s.cwd },
    tools: { register: x => { tool = x } },
  }, async (cmd, data, signal) => {
    calls.push({ cmd, data })
    return runner(cmd, data, signal)
  })
  const step = ({ id = 'msg', turn = 1, text = '一道加法题', kind = 'user', signal, next } = {}) => {
    const input = { id, role: 'user', source: { kind }, content: [
      { type: 'text', text }, { type: 'image', data: 'not included' },
    ] }
    return events['agent/pre-step']({ agent, turn, signal, messages: [input] },
      async () => next ?? { kind: 'enter', messages: [input] })
  }
  const save = (payload = card, signal) => tool.execute(payload, { agent, signal })
  return { tool, step, save, calls, session, agent, stop: () => events['agent/turn-stopping']({ agent, turn: 1 }) }
}

test('DSH manifest, patch and save registration agree', async () => {
  const read = name => readFile(new URL('../dsh-plugin/' + name, import.meta.url), 'utf8')
  const pkg = JSON.parse(await read('package.json'))
  assert.equal(pkg.name, '@local/ldp-public')
  assert.ok((await read(pkg.dsh.bundle.patch)).includes("'" + pkg.name + "'"))
  assert.equal(pkg.exports, './index.js')
  assert.deepEqual(inject, ['workingDirectory', 'tools'])
  const { tool } = fixture()
  assert.equal(tool.name, 'ldp_public_save')
  assert.deepEqual(tool.parameters.required, Object.keys(card))
})

test('one real input adds one context, only text is sent, only one save is attempted', async () => {
  const { step, save, calls, session, tool } = fixture()
  const result = await step()
  assert.equal(result.messages.length, 2)
  assert.equal(result.messages[1].source.kind, 'ldp-public')
  assert.equal(result.messages[1].content[0].text, '虚构参考资料')
  await step()
  await step({ kind: 'ldp-public' })
  assert.deepEqual(calls, [{ cmd: 'hook', data: { prompt: '一道加法题', cwd: session.cwd } }])
  assert.match(await save({ ...card, checked: false }), /未提交/)
  assert.match(await save({ ...card, raw: '不能提交的额外字段' }), /未提交/)
  assert.match(await save({ ...card, evidence: '' }), /未提交/)
  const results = await Promise.all([save(), save()])
  assert.equal(results[0], '虚构回执')
  assert.match(results[1], /已经提交/)
  assert.deepEqual(calls[1], { cmd: 'save', data: card })
  assert.equal(calls.length, 2)
  assert.deepEqual(tool.output.render({}, results[0]), [{ type: 'text', text: '虚构回执' }])
})

test('remote workspace, network path, cancelled input and skipped memory stay inactive', async () => {
  for (const situation of ['remote', 'network', 'abort', 'optout', 'discard', 'empty', 'tool']) {
    const { session, step, save, calls } = fixture()
    if (situation === 'remote') session.remote = true
    if (situation === 'network') session.cwd = '\\\\fictional\\example'
    const opts = {
      abort: { signal: AbortSignal.abort() }, optout: { text: '不要记录这次内容' },
      discard: { next: { kind: 'enter', messages: [] } }, empty: { text: ' ' },
      tool: { kind: 'plugin' },
    }[situation]
    await step(opts)
    await save()
    assert.equal(calls.length, 0, situation)
  }
})

test('workspace or turn change invalidates earlier save rights', async () => {
  for (const situation of ['stop', 'other', 'redirect', 'disabled']) {
    const { step, stop, save, session, calls } = fixture()
    await step()
    if (situation === 'stop') stop()
    if (situation === 'other') await step({ turn: 2, kind: 'plugin' })
    if (situation === 'redirect') session.cwd = 'Z:\\虚构二'
    if (situation === 'disabled') await step({ id: 'next', text: '跳过经验库' })
    await save()
    assert.equal(calls.length, 1)
  }
})

test('missing hook context or failed runner never breaks DSH or enables writes', async () => {
  for (const reply of [null, {}, new Error('private detail')]) {
    const { step, save, calls } = fixture(() => {
      if (reply instanceof Error) throw reply
      return reply
    })
    const result = await step()
    assert.equal(result.messages.length, 1)
    assert.match(await save(), /未启用/)
    assert.equal(calls.length, 1)
  }
})

test('a late hook cannot restore a disabled prompt', async () => {
  let resume
  const { step, save, calls } = fixture(() => new Promise(resolve => { resume = resolve }))
  const delayed = step()
  await new Promise(resolve => setImmediate(resolve))
  await step({ id: 'next', text: '不记录' })
  resume(hook)
  assert.equal((await delayed).messages.length, 1)
  await save()
  assert.equal(calls.length, 1)
})

test('a missing receipt does not count as a successful save', async () => {
  const { step, save } = fixture(cmd => cmd === 'hook' ? hook : null)
  await step()
  assert.match(await save(), /未收到/)
})
