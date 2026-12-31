import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { inject, register } from '../dsh-plugin/index.js'

const card = Object.freeze({
  title: '示例计算', when: '练习加法', method: '取两个正整数相加',
  evidence: '两个一相加得到二', limit: '仅示例', tags: ['虚构'], checked: true,
})
const task = 'a'.repeat(32)
const batch = { entries:[{...card,scope:'general'}] }
const hook = {
  hookSpecificOutput: { hookEventName: 'UserPromptSubmit', additionalContext: 'task_id=' + task + '。虚构参考资料' },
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
  const save = (payload = batch, signal) => tool.execute(payload, { agent, signal })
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
  assert.deepEqual(tool.parameters.required, ['entries'])
  assert.equal(tool.parameters.properties.entries.maxItems,100)
})

test('one real input adds one context, only text is sent, only one save is attempted', async () => {
  const { step, save, calls, session, tool } = fixture()
  const result = await step()
  assert.equal(result.messages.length, 2)
  assert.equal(result.messages[1].source.kind, 'ldp-public')
  assert.equal(result.messages[1].content[0].text, hook.hookSpecificOutput.additionalContext)
  await step()
  await step({ kind: 'ldp-public' })
  assert.equal(calls.length,1)
  assert.equal(calls[0].cmd,'hook')
  assert.equal(calls[0].data.cwd,session.cwd)
  assert.equal(calls[0].data.prompt,'一道加法题')
  assert.equal(calls[0].data.turn_id,'1')
  assert.ok(calls[0].data.session_id)
  assert.match(await save({ ...card, checked: false }), /未提交/)
  assert.match(await save({ ...card, raw: '不能提交的额外字段' }), /未提交/)
  assert.match(await save({ ...card, evidence: '' }), /未提交/)
  const results = await Promise.all([save(), save()])
  assert.equal(results[0], '虚构回执')
  assert.match(results[1], /已经提交/)
  assert.deepEqual(calls[1], { cmd: 'finish', data: {...batch,task_id:task} })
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
    if (situation === 'stop') await stop()
    if (situation === 'other') await step({ turn: 2, kind: 'plugin' })
    if (situation === 'redirect') session.cwd = 'Z:\\虚构二'
    if (situation === 'disabled') await step({ id: 'next', text: '跳过经验库' })
    await save()
    assert.equal(calls.length, situation==='stop'?2:1)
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
test('turn-stopping steers once, accepts a save during continuation and stops',async ()=>{
  const f=fixture(cmd=>cmd==='hook'?hook:cmd==='stop'?{decision:'block',reason:'虚构提醒'}:{ok:true,message:'已保存'})
  const notes=[]
  f.agent.steer=m=>notes.push(m)
  await f.step({text:'验证清单'})
  await f.stop()
  assert.equal(notes.length,1)
  assert.equal(notes[0].source.kind,'ldp-public')
  await f.step({kind:'ldp-public'})
  assert.match(await f.save({...batch,task_id:'b'.repeat(32)}),/未提交/)
  assert.match(await f.save(),/已保存/)
  await f.stop()
  assert.equal(notes.length,1)
  assert.deepEqual(f.calls.map(c=>c.cmd),['hook','stop','finish'])
})

test('a repeated reminder cannot prolong the turn again',async ()=>{
  const f=fixture(cmd=>cmd==='hook'?hook:{decision:'block',reason:'仅一次'})
  let n=0
  f.agent.steer=()=>n++
  await f.step()
  await f.stop()
  await f.stop()
  assert.equal(n,1)
  assert.match(await f.save(),/未启用/)
  assert.equal(f.calls.at(-1).data.stop_hook_active,true)
})
