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
      cwd, signal, windowsHide: true, encoding: 'utf8', timeout: 8000, maxBuffer: 96 * 1024,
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
const parameters = {
  type: 'object', additionalProperties: false,
  required: [...fields, 'tags', 'checked'],
  properties: {
    title: { type: 'string', description: '简短的经验标题' },
    when: { type: 'string', description: '什么时候可以使用' },
    method: { type: 'string', description: '脱敏的通用方法' },
    evidence: { type: 'string', description: '实际验证的结果' },
    limit: { type: 'string', description: '适用范围和限制' },
    tags: { type: 'array', items: { type: 'string' } },
    checked: { type: 'boolean', description: '实际验证通过才可填写 true' },
  },
}

function localDirectory(ctx, agent) {
  if (!agent?.session || ctx.workingDirectory.host(agent.session)) return null
  const cwd = ctx.workingDirectory.get(agent.session)
  return typeof cwd === 'string' && /^[A-Z]:[\\/]/i.test(cwd) ? cwd : null
}

function validCard(data) {
  if (data?.checked !== true || !fields.every(k => typeof data[k] === 'string' && data[k].trim())) return false
  if (!Array.isArray(data.tags) || !data.tags.every(tag => typeof tag === 'string')) return false
  return Object.keys(data).every(k => Object.hasOwn(parameters.properties, k))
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

      const state = { id: input.id, turn, cwd, enabled: false }
      active.set(agent, state)
      const response = await run('hook', { prompt, cwd }, signal)
      const hook = response?.hookSpecificOutput
      if (hook?.hookEventName !== 'UserPromptSubmit' || typeof hook.additionalContext !== 'string' ||
          !hook.additionalContext.trim() || signal?.aborted || active.get(agent) !== state ||
          localDirectory(ctx, agent) !== cwd) return decision
      state.enabled = true
      return { ...decision, messages: [...decision.messages, reference(hook.additionalContext)] }
    } catch {
      return decision
    }
  })

  ctx.on('agent/turn-stopping', ({ agent, turn }) => {
    if (active.get(agent)?.turn === turn) active.delete(agent)
  })

  ctx.tools.register({
    name: 'ldp_public_save',
    description: '本轮验证成功后保存一条可复用方法，仅存本机。禁止写入个人信息、凭据、真实路径和项目原文。用户拒绝记录时跳过。',
    host: 'independent',
    parameters,
    output: { schema: { type: 'string' }, render: (_, text) => [{ type: 'text', text }] },
    async execute(data, { agent, signal }) {
      try {
        const state = active.get(agent)
        if (!state?.enabled || signal?.aborted || state.cwd !== localDirectory(ctx, agent)) {
          return '本轮未启用经验保存，或已经提交过。'
        }
        if (!validCard(data)) return '未提交，请检查经验字段和验证依据。'
        state.enabled = false
        const result = await run('save', data, signal)
        if (result?.ok === true) return result.message || '已保存到本机。'
        if (result?.ok === false) return result.message || '本机经验库未接受此记录。'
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
