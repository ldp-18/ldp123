import { execFile } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { win32 as path } from 'node:path'

export const inject = ['workingDirectory', 'tools']

// Only send input via stdin. Do not resolve executables relative to a project.
function runLocal(command, data, signal) {
  const home = process.env.LOCALAPPDATA
  if (process.platform !== 'win32' || !/^[A-Z]:[\\/]/i.test(home)) return null
  const cwd = path.join(home, 'LdpPublic')
  return new Promise((resolve) => {
    const proc = execFile(path.join(cwd, 'LdpPublic.exe'), [command], {
      cwd, signal, windowsHide: true, encoding: 'utf8', timeout: 15000, maxBuffer: 512 * 1024,
    }, (error, output) => {
      if (error) return resolve(null)
      try {
        resolve(JSON.parse(output.replace(/^\uFEFF/, '')))
      } catch {
        resolve(null)
      }
    })
    proc.stdin?.on('error', () => resolve(null))
    proc.stdin?.end(JSON.stringify(data) + '\n')
  })
}

const fields = ['title', 'when', 'method', 'evidence', 'limit']
const item = {
  type: 'object', additionalProperties: false,
  required: [...fields, 'tags', 'checked', 'scope'],
  properties: {
    scope: { type: 'string', enum: ['project', 'general'] },
    share: { type: 'boolean', description: '仅可同步的脱敏通用方法可设为 true，默认关闭' },
    title: { type: 'string', description: '简短的经验标题' },
    when: { type: 'string', description: '什么时候可以使用' },
    method: { type: 'string', description: '脱敏的通用方法' },
    evidence: { type: 'string', description: '实际验证的结果' },
    limit: { type: 'string', description: '适用范围和限制' },
    tags: { type: 'array', items: { type: 'string' } },
    checked: { type: 'boolean', description: '实际验证通过才可填写 true' },
  },
}

const ids = {type:'array', items:{type:'string'}, maxItems:3}
const parameters = {
  type: 'object', additionalProperties: false, required: ['entries'],
  properties: {
    entries: { type: 'array', items: item, maxItems: 100 },
    task_id: {type:'string', description:'本轮编号，插件会自动核对并填入'},
    used_ids: ids, solved_ids: ids,
  },
}

function localDirectory(ctx, agent) {
  if (!agent?.session || ctx.workingDirectory.host(agent.session)) return null
  const cwd = ctx.workingDirectory.get(agent.session)
  return typeof cwd === 'string' && /^[A-Z]:[\\/]/i.test(cwd) ? cwd : null
}

function reference(text) {
  return Object.freeze({
    id: randomUUID(),
    role: 'user',
    source: Object.freeze({ kind: 'ldp-public' }),
    content: Object.freeze([Object.freeze({ type: 'text', text })]),
  })
}

// The injected runner lets tests exercise the DSH boundary without a real profile or library.
export function register(ctx, run) {
  const active = new WeakMap()
  const sessions = new WeakMap()
  ctx.on('agent/pre-step', async ({ agent, messages, turn, signal }, next) => {
    const decision = await next()
    try {
      if (active.get(agent)?.turn !== turn) active.delete(agent)
      if (decision.kind !== 'enter' || signal?.aborted) return decision
      const input = messages.findLast(m => m.role === 'user' && m.source?.kind === 'user')
      if (!input?.id || !decision.messages.some(m => m.id === input.id)) return decision
      if (active.get(agent)?.id === input.id) return decision
      active.delete(agent)
      const cwd = localDirectory(ctx, agent)
      if (!cwd) return decision
      const prompt = input.content.filter(p => p.type === 'text').map(p => p.text).join('\n').trim()
      if (!prompt || prompt.length > 120000 || /不记录|不要记录|不保存经验|不要保存经验|跳过经验库/.test(prompt)) return decision

      if (!sessions.has(agent)) sessions.set(agent, randomUUID())
      const key = { session_id: sessions.get(agent), turn_id: String(turn), cwd }
      const state = { id: input.id, turn, cwd, key, enabled: false, reminded: false }
      active.set(agent, state)
      const response = await run('hook', { prompt, ...key }, signal)
      const hook = response?.hookSpecificOutput
      if (hook?.hookEventName !== 'UserPromptSubmit' || typeof hook.additionalContext !== 'string' ||
          !hook.additionalContext.trim() || signal?.aborted || active.get(agent) !== state ||
          localDirectory(ctx, agent) !== cwd) return decision
      state.task = hook.additionalContext.match(/task_id=([a-f0-9]{32})\b/)?.[1]
      if (!state.task) return decision
      state.enabled = true
      return { ...decision, messages: [...decision.messages, reference(hook.additionalContext)] }
    } catch {
      return decision
    }
  })

  ctx.on('agent/turn-stopping', async ({ agent, turn, signal }) => {
    const state = active.get(agent)
    if (!state || state.turn !== turn) return
    try {
      if (state.enabled && !signal?.aborted && state.cwd === localDirectory(ctx,agent)) {
        const reply = await run('stop', { ...state.key, stop_hook_active: state.reminded }, signal)
        if (active.get(agent) !== state) return
        if (!state.reminded && reply?.decision === 'block' && typeof reply.reason === 'string' &&
            !signal?.aborted && state.cwd === localDirectory(ctx,agent) && typeof agent.steer === 'function') {
          state.reminded = true
          agent.steer(reference(reply.reason))
          return
        }
      }
    } catch { /* A missing library must not interrupt the user's task. */ }
    if (active.get(agent) === state) active.delete(agent)
  })

  ctx.tools.register({
    name: 'ldp_public_save',
    description: '本轮完成后提交至多 100 条已验证、已脱敏的方法。可只反馈真实采用或解决的编号。用户拒绝时跳过，禁止项目原文或隐私。',
    host: 'independent',
    parameters,
    output: { schema: { type: 'string' }, render: (_, text) => [{ type: 'text', text }] },
    async execute(data, { agent, signal }) {
      try {
        const state = active.get(agent)
        if (!state?.enabled || signal?.aborted || state.cwd !== localDirectory(ctx, agent)) {
          return '本轮未启用经验保存，或已经提交过。'
        }
        if (!Array.isArray(data?.entries) || data.entries.length > 100 ||
            (data.task_id !== undefined && data.task_id !== state.task) ||
            !Object.keys(data).every(k => Object.hasOwn(parameters.properties,k))) return '未提交，请检查经验字段和验证依据。'
        state.enabled = false
        const result = await run('finish', { ...data, task_id: state.task }, signal)
        if (result?.ok === true) return result.message || '已保存到本机。'
        if (result?.ok === false) {
          state.enabled = true
          return result.message || '本机经验库未接受此记录。'
        }
      } catch {
        // Avoid exposing stdout, stderr, paths or prompt text in model-visible errors.
      }
      return '未收到有效保存回执，请在本机经验库中核对。'
    },
  })
}

export function apply(ctx) {
  register(ctx, runLocal)
}
