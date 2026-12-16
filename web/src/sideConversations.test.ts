import { beforeEach, describe, expect, it } from 'vitest'
import { aboutChip, aboutOf, bannerOf, chipsInto, citesOf, inPickerOrder, linesAt, newForTheThreadTab, pickerLine, placeCards, projectFor, readLine, side, withDraft, type ReplyDraft, type SideConversation, type TalkableAgent } from './sideConversations'
import { store } from './store'
import type { Member, Post } from './types'

// Lumen Labs: Alex talks privately about a thread in #checkout-app (project Checkout app, id 1). researcher is Alex's own agent, reviewer a team
// agent in Checkout app and Docs site, fixer is Sam's agent.
const member = (id: number, handle: string, displayName = handle, kind: Member['kind'] = 'agent'): Member => ({ id, kind, handle, displayName, removed: false, role: null,
  ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false })
const checkoutApp = { id: 1, name: 'Checkout app' }, docsSite = { id: 2, name: 'Docs site' }
const researcher: TalkableAgent = { agentId: 10, team: false, ownerId: 1, mayMessage: true, why: null, projects: [] }
const reviewer: TalkableAgent = { agentId: 11, team: true, ownerId: null, mayMessage: true, why: null, projects: [docsSite, checkoutApp] }
const fixer: TalkableAgent = { agentId: 12, team: false, ownerId: 3, mayMessage: false, projects: [],
  why: "Sam's agent: it takes work only from Sam here. Start a conversation with Sam and add it there." }

beforeEach(() => {
  store.meId = 1
  store.members = [member(1, 'alex', 'Alex', 'person'), member(3, 'sam', 'Sam', 'person'), member(10, 'researcher'), member(11, 'reviewer'), member(12, 'fixer')]
})

describe('Talk privately’s agent picker', () => {
  it('says an agent of your own is yours', () => {
    expect(pickerLine(researcher, checkoutApp.id)).toBe('Your agent')
  })

  it('says a team agent works in the thread’s project when it’s in it', () => {
    expect(pickerLine(reviewer, checkoutApp.id)).toBe('Team agent · works in Checkout app')
  })

  it('says why someone else’s agent is greyed out, in its first sentence', () => {
    expect(pickerLine(fixer, checkoutApp.id)).toBe("Sam's agent: it takes work only from Sam here.")
  })

  it('offers the agents you may message first, then the others', () => {
    expect(inPickerOrder([fixer, reviewer, researcher]).map(a => a.agentId)).toEqual([researcher.agentId, reviewer.agentId, fixer.agentId])
  })
})

describe('where a side conversation’s agent works', () => {
  it('is the thread’s project for a team agent in it', () => {
    expect(projectFor(reviewer, checkoutApp.id)).toEqual(checkoutApp)
  })

  it('is the team agent’s first project of yours when the thread is in none of them', () => {
    expect(projectFor(reviewer, null)).toEqual(docsSite)
  })

  it('is no project for a personal agent: its own direct message', () => {
    expect(projectFor(researcher, checkoutApp.id)).toBeNull()
  })
})

describe('cites in an agent’s answer', () => {
  it('marks where each cite stands, so the sentence around it keeps reading', () => {
    expect(citesOf('[Post 3] identifies that the export re-derives VAT.').text).toBe('\uE0003\uE001 identifies that the export re-derives VAT.')
  })

  it('lists each post it cites once, in the order first cited', () => {
    expect(citesOf('Sam said so [post 221]. Rosa asked [post 223] and fixer agreed [post 221].').ids).toEqual([221, 223])
  })

  it('reads the spellings models write besides [post 221]', () => {
    expect(citesOf('One [post:221], two [Post #223].').ids).toEqual([221, 223])
  })

  it('leaves an answer that cites nothing as it is', () => {
    expect(citesOf('In plain words: refunds will match the cart.')).toEqual({ text: 'In plain words: refunds will match the cart.', ids: [] })
  })

  it('puts a chip where each cite was in the rendered answer', () => {
    expect(chipsInto('<p>\uE0003\uE001 identifies it.</p>', id => `<button data-cite="${id}"></button>`)).toBe('<p><button data-cite="3"></button> identifies it.</p>')
  })
})

describe('a side conversation’s banner', () => {
  it('says only you and the agent see it when the agent is in the thread’s channel', () => {
    expect(bannerOf('researcher', 'checkout-app', true, true).lead).toBe('Only you and researcher see this.')
  })

  it('says the agent reads only this thread, because you can, when it isn’t in the channel', () => {
    expect(bannerOf('reviewer', 'payments-incidents', false, false)).toEqual({ lead: "reviewer isn't in #payments-incidents.",
      rest: 'It may read this thread, and only this thread, because you can. It stops if you leave the channel.', outside: true })
  })

  it('says where the thread’s text goes for a personal agent that isn’t in the channel', () => {
    expect(bannerOf('researcher', 'payments-incidents', false, true).rest).toContain("The thread's text goes to your machine, where researcher runs.")
  })
})

describe('the reply box’s about chip', () => {
  it('names the post until the first message is sent', () => {
    expect(aboutChip("fixer's message", 'Refunds round VAT differently')).toBe("About fixer's message · Refunds round VAT differently")
  })

  it('names the thread after that', () => {
    expect(aboutChip(null, 'Refunds round VAT differently')).toBe('About Refunds round VAT differently')
  })
})

describe('what a side conversation is about', () => {
  const post = (id: number, threadId: number | null, meta: any = null): Post => ({ id, channelId: 9, threadId, authorId: 10, body: 'x', kind: 'text', createdAt: 0, meta } as Post)

  it('is its first message’s about', () => {
    expect(aboutOf(post(340, null, { about: { threadId: 212, postId: 214 } }))).toEqual({ threadId: 212, postId: 214 })
  })

  it('is the same for an answer in it, from the side conversation on screen', () => {
    side.feed = { channelId: 9, posts: [], thread: { rootId: 340, root: post(340, null, { about: { threadId: 212, postId: null } }), replies: [], agents: [], startedBy: 1 } }
    expect(aboutOf(post(341, 340))).toEqual({ threadId: 212, postId: null })
  })

  it('is nothing for a post in an ordinary thread', () => {
    side.feed = null
    expect(aboutOf(post(51, 50))).toBeNull()
  })
})

// researcher's drafts in Alex's side conversation (thread 340) about Rosa's thread 212 in #checkout-app
const draft = (id: string, postId: number | null): ReplyDraft => ({ id, agentId: 10, threadId: 212, sideThreadId: 340, text: 'Cut-over by order date or refund date?',
  at: 0, postId, channelId: 3, channel: 'checkout-app', threadTitle: 'Refunds round VAT differently from the cart', canReply: true })

describe('A draft reply’s card in the side conversation', () => {
  it('sits under researcher’s reply in the turn it drafted it in', () => {
    expect(placeCards([draft('d1', 342)], [341, 342, 343]).under.get(342)?.map(d => d.id)).toEqual(['d1'])
  })

  it('comes after everything while that reply isn’t there yet', () => {
    expect(placeCards([draft('d1', 342)], [341]).after.map(d => d.id)).toEqual(['d1'])
  })

  it('comes after everything when the turn wrote no reply', () => {
    expect(placeCards([draft('d1', null)], [341]).after.map(d => d.id)).toEqual(['d1'])
  })
})

describe('Putting a draft in the reply box', () => {
  it('fills an empty reply box with the draft', () => {
    expect(withDraft('', null, 'Cut-over by order date?')).toBe('Cut-over by order date?')
  })

  it('keeps what Alex typed, under the draft', () => {
    expect(withDraft('Also: thanks fixer!', null, 'Cut-over by order date?')).toBe('Cut-over by order date?\nAlso: thanks fixer!')
  })

  it('swaps a draft put there before, untouched, for the newer one', () => {
    expect(withDraft('By order date?', 'By order date?', 'Cut-over by order date?')).toBe('Cut-over by order date?')
  })

  it('keeps a draft put there before once Alex changed it', () => {
    expect(withDraft('By order date, right?', 'By order date?', 'Cut-over by order date?')).toBe('Cut-over by order date?\nBy order date, right?')
  })
})

/** A side conversation beside the thread whose agent has read up to some post: newReplies is how many came after. */
const aSide = (threadId: number, newReplies: number | null): SideConversation =>
  ({ threadId, channelId: 9, agentId: 3, postId: null, lastAt: 0, agentInChannel: true, personal: true, newReplies, reads: [] })

describe('the Thread tab’s count of what’s new', () => {
  beforeEach(() => { side.list = [aSide(340, 3), aSide(341, null)]; side.pending = null })

  it('says how many replies the agent hasn’t read while its side conversation shows', () => {
    side.tab = 340
    expect(newForTheThreadTab()).toBe(3)
  })

  it('says nothing while the thread itself shows', () => {
    side.tab = 'thread'
    expect(newForTheThreadTab()).toBeNull()
  })

  it('says nothing before the agent has read the thread', () => {
    side.tab = 341
    expect(newForTheThreadTab()).toBeNull()
  })

  it('says nothing when the agent has read everything', () => {
    side.list = [aSide(340, 0)]
    side.tab = 340
    expect(newForTheThreadTab()).toBeNull()
  })
})

describe('the line when the agent reads the thread', () => {
  it('names the thread and how many posts the first time', () => {
    expect(readLine('researcher', { at: 1, agentId: 3, posts: 6, first: true }, 'Refunds round VAT…'))
      .toEqual({ lead: 'researcher read the thread', bold: 'Refunds round VAT…', rest: '(6 posts)' })
  })

  it('says how many new replies it read after that', () => {
    expect(readLine('researcher', { at: 1, agentId: 3, posts: 3, first: false }, 'Refunds round VAT…'))
      .toEqual({ lead: 'researcher read', bold: '3 new replies', rest: 'since it last read' })
  })

  it('says one new reply in the singular', () => {
    expect(readLine('researcher', { at: 1, agentId: 3, posts: 1, first: false }, 'x').bold).toBe('1 new reply')
  })
})

describe('where the lines go among a thread’s replies', () => {
  it('puts each line before the first reply that came after it, and the rest at the end', () => {
    const lines = [{ at: 15 }, { at: 25 }, { at: 99 }]
    expect(linesAt([10, 20, 30], lines)).toEqual([[], [lines[0]], [lines[1]], [lines[2]]])
  })
})
