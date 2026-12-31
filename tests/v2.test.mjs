import {test} from 'node:test'
import assert from 'node:assert/strict'
import {mkdtempSync, mkdirSync, readFileSync, writeFileSync, existsSync, readdirSync} from 'node:fs'
import {tmpdir} from 'node:os'
import {join} from 'node:path'
import {fileURLToPath} from 'node:url'
import {spawnSync} from 'node:child_process'

const root=fileURLToPath(new URL('../',import.meta.url))
const text=p=>readFileSync(p,'utf8')
const parse=p=>JSON.parse(text(p))
const card={title:'合成检查样例',when:'虚构数据需要复核',method:'使用双重计数检查测试样本。',evidence:'两种计数相同',limit:'仅限合成数据',tags:['模拟'],checked:true,scope:'project'}

test('Windows 2.0 · 在独立用户目录验证迁移、检索、提醒与私有同步',{skip:process.platform!=='win32',timeout:360000},async t=>{
  const box=mkdtempSync(join(tmpdir(),'LDP V2 模拟 & '))
  const home=join(box,'LdpPublic'), dir=join(home,'data'), codex=join(box,'codex')
  const exe=join(home,'LdpPublic.exe'), config=join(codex,'config.toml'), local=join(dir,'local.json')
  const env={...process.env,LDP_PUBLIC_SANDBOX:box,CODEX_HOME:codex,LOCALAPPDATA:box,TEMP:box,TMP:box}
  const call=(file,args,input='',cwd=root,status=0)=>{
    const r=spawnSync(file,args,{encoding:'utf8',input,cwd,env,timeout:100000,windowsHide:true})
    if(r.error) throw r.error
    assert.equal(r.status,status,r.stdout+' '+r.stderr)
    return r.stdout.trim()
  }
  const cmd=(name,cwd=root,status=0)=>call(process.env.ComSpec,['/d','/c',name+'.cmd'],'',cwd,status)
  const pipe=(name,data)=>JSON.parse(call(exe,[name],JSON.stringify(data)+'\n'))
  const context=input=>pipe('hook',input).hookSpecificOutput.additionalContext
  const getId=msg=>msg.match(/task_id=([0-9a-f]{32})/)[1]
  const submit=(task_id,entries=[],other={})=>pipe('finish',{task_id,entries,...other})
  const q={session_id:'example',turn_id:'one',cwd:'Z:\\mock\\one',prompt:'请验证 CSV 逗号换行，检查测试样本'}
  mkdirSync(codex)
  const original='# simulated configuration\r\n[features]\r\nsample = true\r\n'
  writeFileSync(config,original)
  await t.test('升级 v1 配置、保留外部修改、可撤销且可重复安装',()=>{
    if(process.env.LDP_V1_KIT){
      cmd('install',process.env.LDP_V1_KIT)
      cmd('connect-codex',process.env.LDP_V1_KIT)
      assert.ok(pipe('save',{...card,title:'旧版合成数据',method:'旧版验证方法仅用于测试'}).ok)
    }else{
      cmd('install')
      cmd('connect-codex')
      const section=join(home,'codex.section')
      const old=text(section).replaceAll('MANAGED V2','MANAGED V1').replace(/\r?\n\[\[hooks\.Stop\]\][\s\S]*?(?=# <<<)/,'')
      writeFileSync(section,old)
      writeFileSync(config,original+old)
      const legacy={...card,title:'旧版合成数据',method:'旧版验证方法仅用于测试',id:'local-'+'b'.repeat(32)}
      delete legacy.scope
      writeFileSync(local,JSON.stringify({version:1,cards:[legacy]}))
    }
    const keep=text(local)
    assert.match(text(config),/MANAGED V1/)
    writeFileSync(config,text(config)+'# separate addition\n')
    cmd('install')
    assert.equal(text(join(dir,'before-v2.json')),keep)
    const installed=text(config)
    assert.ok(installed.startsWith(original))
    assert.ok(installed.endsWith('# separate addition\n'))
    assert.doesNotMatch(installed,/MANAGED V1/)
    assert.equal(installed.match(/\[\[hooks\.Stop\]\]/g).length,1)
    cmd('connect-codex')
    assert.equal(text(config),installed)
    const commands=[...installed.matchAll(/^command = (".*")\r?$/gm)].map(m=>JSON.parse(m[1]))
    assert.equal(commands.length,3)
    const input=JSON.stringify({...q,prompt:'验证测试配置',session_id:'config-check'})+'\n'
    const runHook=command=>{
      assert.ok(command.startsWith('"'+exe.replaceAll('\\','/')+'" '))
      const r=spawnSync(process.env.ComSpec,['/d','/c','"'+command+'"'],{
        cwd:root,env,input,windowsHide:true,encoding:'utf8',windowsVerbatimArguments:true,timeout:15000})
      assert.equal(r.status,0,r.stderr)
      return JSON.parse(r.stdout)
    }
    const task=getId(runHook(commands[1]).hookSpecificOutput.additionalContext)
    assert.ok(runHook(commands[2]).reason.includes(task))
    assert.deepEqual(runHook(commands[2]),{})
    cmd('disconnect-codex')
    assert.equal(text(config),original+'# separate addition\n')
    assert.ok(context({...q,prompt:'旧版合成数据'}).includes('旧版合成数据'))
    assert.equal(text(join(dir,'before-v2.json')),keep)
    assert.equal(parse(local).version,2)
    assert.equal(parse(local).cards.length,1)
    assert.equal(parse(local).cards[0].share,false)
  })

  await t.test('提醒恰好一次，继续后可提交，重复保存和失效编号被拒绝',()=>{
    const id=getId(context(q))
    const first=pipe('stop',q)
    assert.equal(first.decision,'block')
    assert.ok(first.reason.includes(id))
    assert.deepEqual(pipe('hook',{...q,prompt:first.reason}),{})
    assert.ok(submit(id,[card]).ok)
    assert.deepEqual(pipe('stop',q),{})
    assert.equal(submit(id,[card]).ok,false)
    const unused=getId(context(q))
    assert.equal(pipe('stop',q).decision,'block')
    assert.deepEqual(pipe('stop',q),{})
    assert.equal(submit(unused,[card]).ok,false)
    const next=getId(context(q))
    assert.deepEqual(pipe('stop',{...q,stop_hook_active:true}),{})
    assert.equal(submit(next,[card]).ok,false)
    const other=getId(context(q))
    assert.deepEqual(pipe('hook',{...q,prompt:'这次不记录'}),{})
    assert.equal(submit(other,[card]).ok,false)
    context({...q,prompt:'请问这些是什么？'})
    assert.deepEqual(pipe('stop',q),{})
    assert.ok(!text(local).includes(q.prompt))
    assert.ok(!text(local).includes('mock'))
  })

  await t.test('不同目录与子目录隔离，通用记录可跨目录复用',()=>{
    const own=context({...q,prompt:card.title})
    assert.ok(own.includes(card.title))
    const id=getId(own)
    assert.ok(submit(id,[{...card,scope:'general',title:'通用虚构样例',method:'使用全局的合成验证。',share:true}]).ok)
    for(const cwd of [q.cwd+'\\child','Z:\\mock\\other','']){
      const msg=context({...q,cwd,prompt:card.title+' 通用虚构样例'})
      assert.ok(!msg.includes(card.title))
      assert.ok(msg.includes('通用虚构样例'))
      if(!cwd) assert.equal(submit(getId(msg),[card]).ok,false)
    }
    assert.ok(context({...q,cwd:'z:/MOCK/ONE/',prompt:card.title}).includes(card.title))
    assert.ok(parse(local).cards.every(x=>!x.share))
  })

  await t.test('补充依据与标签，保留旧版，冲突和隐私逐条跳过',()=>{
    const old=parse(local).cards.find(x=>x.title===card.title)
    const id=getId(context(q))
    const r=submit(id,[{...card,tags:['复测'],evidence:'第二次验证一致'},
        {...card,limit:'新的限制'},{...card,title:'合成 sample@example.invalid'},
        {...card,checked:false},{...card,method:'这是互相冲突的另一种处理方法'}])
    assert.equal(r.ok,true)
    assert.match(r.message,/1 \/ 5/)
    const db=parse(local)
    const merged=db.cards.find(x=>x.id===old.id)
    assert.deepEqual(merged.tags,['模拟','复测'])
    assert.match(merged.evidence,/第二次/)
    assert.equal(db.history[0].previous.evidence,old.evidence)
    assert.ok(!text(local).includes('sample@example.invalid'))
    assert.ok(!text(local).includes('新的限制'))
  })

  await t.test('仅对本轮卡片记采用和解决，失败不重复计数',()=>{
    const pub='pub-csv-fields', before=parse(local).stats[pub]??{offered:0,used:0,solved:0}
    const id=getId(context(q))
    assert.equal(submit(id,[],{used_ids:['pub-outside']}).ok,false)
    assert.equal(submit(id,[],{solved_ids:[pub]}).ok,false)
    const data={used_ids:[pub,pub],solved_ids:[pub]}
    assert.equal(submit(id,[],data).ok,true)
    assert.equal(submit(id,[],data).ok,false)
    assert.deepEqual(parse(local).stats[pub],{offered:before.offered+1,used:before.used+1,solved:before.solved+1})
  })
  await t.test('一次提交 100 条，拒绝超限批次，多个任务独立',()=>{
    const list=Array.from({length:100},(_,i)=>({...card,title:'模拟记录'+i,method:'复现第'+i+'个合成样本'}))
    const x=getId(context(q)), y=getId(context({...q,session_id:'other'}))
    const n=parse(local).cards.length
    assert.equal(submit(x,[...list,card]).ok,false)
    assert.equal(parse(local).cards.length,n)
    assert.ok(submit(x,list).ok)
    assert.equal(parse(local).cards.length,n+100)
    assert.ok(submit(y,[]).ok)
    assert.deepEqual(pipe('stop',q),{})
  })
  await t.test('安装器仅调用隔离的 DSH 命令，路径含空格和符号时仍能接入和撤销',()=>{
    mkdirSync(join(box,'bin'),{recursive:true})
    const stub=join(box,'bin','dsh.cmd')
    writeFileSync(stub,['@echo off','if not "%~1"=="plugin" exit /b 1','if not "%~2"=="--profile" exit /b 2',
      'if not "%~3"=="desktop" exit /b 3','if "%~4"=="add" if exist "%~5\\package.json" exit /b 0',
      'if "%~4"=="remove" if "%~5"=="@local/ldp-public" exit /b 0','exit /b 4',''].join('\r\n'))
    call(exe,['connect-dsh'])
    assert.equal(text(join(home,'dsh.installed')),'2')
    call(exe,['disconnect-dsh'])
    assert.ok(!existsSync(join(home,'dsh.installed')))
  })
  await t.test('DSH 使用实际程序检索，结束提醒后保存到正确的项目',async()=>{
    const {pathToFileURL}=await import('node:url')
    const {apply}=await import(pathToFileURL(join(home,'dsh-plugin','index.js')).href)
    const events={}, notes=[]
    let save
    const old={...process.env}
    Object.assign(process.env,env)
    try{
      apply({on:(k,f)=>{events[k]=f},workingDirectory:{get:()=>q.cwd,host:()=>null},tools:{register:o=>{save=o.execute}}})
      const agent={session:{},steer:m=>notes.push(m)}
      const message={id:'fake',role:'user',source:{kind:'user'},content:[{type:'text',text:'修复合成检查样例'}]}
      const state={agent,turn:8,messages:[message]}
      const res=await events['agent/pre-step'](state,()=>({kind:'enter',messages:[message]}))
      assert.ok(res.messages[1].content[0].text.includes(card.title))
      await events['agent/turn-stopping'](state)
      assert.equal(notes.length,1)
      assert.match(await save({entries:[{...card,title:'转接测试',method:'检查两端的模拟结果'}]},{agent}),/已保存到当前项目/)
      await events['agent/turn-stopping'](state)
      assert.equal(notes.length,1)
      assert.ok(context({...q,prompt:'转接测试'}).includes('转接测试'))
    }finally{
      for(const name of ['LDP_PUBLIC_SANDBOX','CODEX_HOME','LOCALAPPDATA']){
        if(old[name]===undefined) delete process.env[name]
        else process.env[name]=old[name]
      }
    }
  })
  await t.test('管理、恢复及私有仓库的离线模拟',()=>{
    const csc=['Framework64','Framework'].map(f=>join(process.env.SystemRoot,'Microsoft.NET',f,'v4.0.30319','csc.exe')).find(existsSync)
    const harness=join(box,'harness.exe')
    const src=readdirSync(join(root,'src')).filter(n=>n.endsWith('.cs')).map(n=>join(root,'src',n))
    call(csc,['/nologo','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/main:LdpPublic.Verification','/out:'+harness,...src,join(root,'tests','management.cs')])
    assert.match(call(harness,[]),/CHECKED/)
  })
})
