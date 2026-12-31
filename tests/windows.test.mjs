import { test } from 'node:test'
import assert from 'node:assert/strict'
import { mkdtempSync, readFileSync, writeFileSync, mkdirSync, existsSync, readdirSync } from 'node:fs'
import { spawnSync, spawn } from 'node:child_process'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const root = fileURLToPath(new URL('../', import.meta.url))
const read = f => readFileSync(f, 'utf8')
const data = f => JSON.parse(read(f))
const example = {
  title: '校对模拟清单', when: '样本清单计数需要复查', method: '先找出重复编号，再逐项核对样本。',
  evidence: '三个模拟项目已验证', limit: '适用于短清单', tags: ['模拟'], checked: true,
}

test('Windows · 隔离安装、配置恢复、MCP、更新与卸载', { skip: process.platform !== 'win32', timeout: 240000 }, async t => {
  const box = mkdtempSync(join(tmpdir(), 'LDP 测试 & 离线-'))
  const base = join(box, 'LdpPublic')
  const exe = join(base, 'LdpPublic.exe')
  const codex = join(box, 'codex')
  const config = join(codex, 'config.toml')
  const local = join(base, 'data', 'local.json')
  const cache = join(base, 'data', 'public-cache.json')
  const link = join(box, 'desktop', 'LDP 公共经验库.lnk')
  const env = { ...process.env, LDP_PUBLIC_SANDBOX: box, CODEX_HOME: codex, LOCALAPPDATA: box }
  function run(file, args, input = '', status = 0) {
    const p = spawnSync(file, args, { cwd: root, env, input, encoding: 'utf8', windowsHide: true, timeout: 80000 })
    if (p.error) throw p.error
    assert.equal(p.status, status, JSON.stringify({ args, out: p.stdout, err: p.stderr }))
    return p.stdout.trim()
  }
  const cmd = (name, code = 0) => run(process.env.ComSpec, ['/d', '/c', name + '.cmd'], '', code)
  const json = (name, body) => JSON.parse(run(exe, [name], JSON.stringify(body) + '\n'))
  const search = q => JSON.parse(run(exe, ['search', q]))
  const getFeed = () => data(join(root, 'knowledge', 'public.json'))
  const candidate = join(box, 'candidate.json')
  const original = '# 保留已有配置\r\n[features]\r\nexample = true\r\n'
  mkdirSync(codex)
  writeFileSync(config, original)
  cmd('install')
  assert.ok(existsSync(exe) && existsSync(join(base, 'Library.exe')))
  assert.ok(existsSync(link), '应在隔离桌面生成快捷方式')
  assert.equal(read(config), original, '默认不变更 Codex')
  assert.equal(data(join(base, 'dsh-plugin', 'package.json')).name, '@local/ldp-public')
  assert.equal(search('CSV 逗号换行')[0].card.id, 'pub-csv-fields')
  assert.equal(search('编号前导零')[0].card.id, 'pub-leading-zero')
  assert.equal(search('JSON BOM')[0].card.id, 'pub-json-bom')
  assert.equal(search('xzxzxzxz').length, 0)
  assert.ok(!existsSync(local))

  await t.test('接入、重复执行、手动修改保护、撤销', () => {
    cmd('connect-codex')
    const connected = read(config)
    assert.ok(connected.startsWith(original))
    assert.match(connected, /mcp_servers\.ldp_public/)
    assert.match(connected, /hooks\.UserPromptSubmit/)
    cmd('connect-codex')
    assert.equal(read(config), connected)
    writeFileSync(config, connected.replace('timeout = 5', 'timeout = 8'))
    cmd('disconnect-codex', 1)
    assert.match(read(config), /timeout = 8/)
    writeFileSync(config, connected + '# keep\n')
    cmd('disconnect-codex')
    assert.equal(read(config), original + '# keep\n')
  })

  await t.test('钩子最小化记录、跳过、空查询与异常输入', () => {
    const response = json('hook', {prompt: 'CSV 逗号换行'})
    assert.equal(response.hookSpecificOutput.hookEventName, 'UserPromptSubmit')
    assert.match(response.hookSpecificOutput.additionalContext, /pub-csv-fields/)
    assert.deepEqual(json('hook', {prompt:'这次不要记录 CSV'}), {})
    assert.deepEqual(json('hook', {prompt:'跳过经验库'}), {})
    assert.deepEqual(json('hook', {}), {})
    assert.equal(run(exe, ['hook'], '{\n'), '{}')
    assert.equal(data(local).cards.length,0)
    assert.ok(!read(local).includes('CSV 逗号换行'))
  })

  await t.test('仅保存经过确认的本机摘要，拦截敏感格式，防止重复', () => {
    assert.ok(!json('save', {...example, checked:false}).ok)
    assert.ok(!json('save', {...example, title:'测试邮箱 test@example.invalid'}).ok)
    assert.ok(!json('save', {...example, method:'请复制虚构位置 Z:\\Sample\\files'}).ok)
    assert.ok(!json('save', {...example, tags:Array.from({length:9},(_,i)=>String(i))}).ok)
    assert.equal(data(local).cards.length,0)
    assert.ok(!read(local).includes('test@example.invalid'))
    assert.ok(json('save', example).ok)
    const first = read(local)
    assert.match(json('save', example).message, /重复/)
    assert.ok(!json('save', {...example, method:'不同的方法内容'}).ok)
    assert.equal(read(local), first)
    assert.equal(search('模拟清单')[0].source, '本机')
    assert.ok(!read(join(base,'public.json')).includes(example.title))
  })

  await t.test('多个进程保存不会互相覆盖', async () => {
    await Promise.all(Array.from({length:4}, (_,i) => new Promise((resolve,reject) => {
      const p = spawn(exe,['save'],{cwd:box,env,windowsHide:true})
      let text = ''
      p.stdout.setEncoding('utf8').on('data', chunk => { text += chunk })
      p.once('error',reject)
      p.once('close',code => {
        try { assert.equal(code,0); assert.equal(JSON.parse(text).ok,true); resolve() } catch(e){ reject(e) }
      })
      p.stdin.end(JSON.stringify({...example,title:'临时样本'+i,method:'按序复核第'+i+'组模拟输入'})+'\n')
    })))
    assert.equal(data(local).cards.length,5)
  })

  await t.test('MCP 协商、检索、保存、未知方法与解析恢复', () => {
    const rpc = (id,method,params) => JSON.stringify({jsonrpc:'2.0',id,method,params})
    const call = (id,name,args) => rpc(id,'tools/call',{name,arguments:args})
    const task_id=json('hook',{prompt:'测试清单',cwd:box,session_id:'model'}).hookSpecificOutput.additionalContext.match(/task_id=([a-f0-9]{32})/)[1]
    const input = [
      rpc(1,'initialize',{protocolVersion:'2025-06-18'}),
      rpc(undefined,'notifications/initialized',{}),rpc(2,'tools/list',{}),
      call(3,'ldp_public_search',{query:'CSV'}), call(4,'ldp_public_save',{task_id,entries:[{...example,scope:'general'}]}),
      call(5,'ldp_public_save',{...example,checked:false}),rpc(6,'not-implemented',{}),
      '{',rpc(7,'ping',{})
    ].join('\n')+'\n'
    const rows = run(exe,['mcp'],input).split(/\r?\n/).map(JSON.parse)
    assert.equal(rows.length,8)
    assert.equal(rows[0].result.protocolVersion,'2025-06-18')
    assert.deepEqual(rows[1].result.tools.map(x=>x.name),['ldp_public_search','ldp_public_save'])
    assert.match(rows[2].result.content[0].text,/pub-csv-fields/)
    assert.equal(rows[3].result.isError,false)
    assert.equal(rows[4].result.isError,true)
    assert.equal(rows[5].error.code,-32601)
    assert.equal(rows[6].error.code,-32700)
    assert.equal(rows[7].id,7)
  })

  await t.test('DSH 适配器真实进程与本机 JSON 往返', async () => {
    const entry = pathToFileURL(join(base,'dsh-plugin','index.js')).href
    const { apply } = await import(entry)
    const events = {}
    let save
    apply({ on: (key,fn) => { events[key] = fn }, tools:{ register: tool => { save = tool } },
      workingDirectory:{ host: () => null, get: () => box } })
    const agent = { session:{} }
    const msg = {id:'sample', role:'user',source:{kind:'user'},content:[{type:'text',text:'CSV 逗号换行'}]}
    const previous = { app:process.env.LOCALAPPDATA, sandbox:process.env.LDP_PUBLIC_SANDBOX }
    process.env.LOCALAPPDATA = box
    process.env.LDP_PUBLIC_SANDBOX = box
    try {
      const response = await events['agent/pre-step']({agent,turn:1,messages:[msg]},
        () => ({kind:'enter',messages:[msg]}))
      assert.equal(response.messages.length,2)
      assert.match(response.messages[1].content[0].text,/pub-csv-fields/)
      const outcome = await save.execute({entries:[{...example,scope:'general',title:'插件验证样本',method:'仅用插件传入模拟样本。'}]}, {agent})
      assert.match(outcome,/已保存到本机/)
      assert.ok(data(local).cards.some(c=>c.title==='插件验证样本'))
    } finally {
      if (previous.app === undefined) delete process.env.LOCALAPPDATA
      else process.env.LOCALAPPDATA = previous.app
      if (previous.sandbox === undefined) delete process.env.LDP_PUBLIC_SANDBOX
      else process.env.LDP_PUBLIC_SANDBOX = previous.sandbox
    }
  })

  await t.test('新旧版本、坏包回退、重装和卸载', () => {
    const keep = read(local)
    const feed = getFeed()
    const update = (payload, status=0) => {
      writeFileSync(candidate, JSON.stringify(payload))
      return run(exe,['import-feed',candidate],'',status)
    }
    assert.match(update(feed),/最新/)
    const next = {...feed,version:feed.version+1,
      cards:[{...example,id:'pub-demo-update',title:'隔离更新样本'},...feed.cards]}
    update(next)
    assert.equal(search('隔离更新样本')[0].card.id,'pub-demo-update')
    const saved = read(cache)
    update(feed,1)
    update({version:99,cards:[]},1)
    update({...next,version:next.version+1,cards:[...next.cards,next.cards[0]]},1)
    assert.equal(read(cache),saved)
    writeFileSync(cache,'{')
    assert.equal(search('CSV 逗号')[0].card.id,'pub-csv-fields')
    update(next)
    cmd('install')
    assert.equal(read(local),keep)
    assert.equal(search('隔离更新样本')[0].card.id,'pub-demo-update')
    cmd('connect-codex')
    cmd('uninstall')
    assert.equal(read(local),keep)
    assert.equal(read(config),original+'# keep\n')
    assert.ok(!existsSync(exe) && !existsSync(link))
    assert.ok(!readdirSync(join(base,'data')).some(n=>n.endsWith('.tmp')))
  })
})
