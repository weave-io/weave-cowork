// The board both sides are tested on: Rosa's "Retry flow" in #checkout-app (invented data), written with the layout's own writers. Its Yjs
// state is tests/CoWork.Server.Tests/Fixtures/whiteboards/retry-flow.yjs (web/scripts/whiteboard-fixtures.mjs writes it), which the server's
// reader (WhiteboardLayout.cs) is tested against. Yjs client 1 writes it all, so the same code always writes the same bytes.
import * as Y from 'yjs'
import { addPart, removeParts } from './layout'

export const ROSA = 2
export const SAM = 3

export function retryFlow(): Y.Doc {
  const doc = new Y.Doc()
  doc.clientID = 1
  addPart(doc, 'section', { x: 50, y: 60, w: 790, h: 400, text: 'Happy path', by: ROSA })
  addPart(doc, 'shape', { x: 90, y: 190, w: 150, h: 62, text: 'Charge card', by: ROSA, section: 's1' })
  addPart(doc, 'shape', { x: 300, y: 166, w: 150, h: 110, text: 'Declined?', shape: 'diamond', by: ROSA, section: 's1' })
  addPart(doc, 'shape', { x: 520, y: 190, w: 150, h: 62, text: 'Retry in 1 h', by: ROSA, section: 's1' })
  addPart(doc, 'shape', { x: 300, y: 360, w: 150, h: 52, text: 'Order paid', shape: 'pill', by: ROSA, section: 's1' })
  addPart(doc, 'shape', { x: 650, y: 360, w: 160, h: 56, text: 'Email customer', by: ROSA, section: 's1' })
  addPart(doc, 'arrow', { from: 'b1', to: 'b2', by: ROSA })
  addPart(doc, 'arrow', { from: 'b2', to: 'b3', text: 'yes', by: ROSA })
  addPart(doc, 'arrow', { from: 'b2', to: 'b4', text: 'no', by: ROSA })
  addPart(doc, 'arrow', { from: 'b3', to: 'b5', text: 'after 3 tries', by: ROSA })
  addPart(doc, 'stroke', { x: 480, y: 162, w: 230, h: 120, points: [[5, 60], [60, 8.5], [170, 4], [226, 58], [168, 115.2], [55, 112], [5, 60]], by: ROSA, section: 's1' })
  addPart(doc, 'text', { x: 560, y: 110, w: 160, h: 24, text: '3 tries? or 24 h?', by: ROSA, section: 's1' })
  addPart(doc, 'sticky', { x: 900, y: 90, w: 170, h: 130, text: 'Customers get 3 emails for one decline', by: SAM })
  addPart(doc, 'sticky', { x: 1110, y: 150, w: 170, h: 130, text: 'Bank says "do not honour": retrying won\'t help', color: 'pink', by: SAM })
  addPart(doc, 'sticky', { x: 950, y: 300, w: 170, h: 130, text: 'Support can\'t see which retry failed', by: SAM })
  addPart(doc, 'sticky', { x: 1180, y: 330, w: 170, h: 130, text: 'They update the card and we retry the old one', color: 'green', by: SAM })
  // Sam's fifth sticky, taken back: n5 is never given again
  addPart(doc, 'sticky', { x: 900, y: 480, w: 170, h: 130, text: 'Duplicate', by: SAM })
  removeParts(doc, ['n5'])
  addPart(doc, 'sticky', { x: 1120, y: 500, w: 170, h: 130, text: 'Ask the bank about retry windows', color: 'lilac', by: SAM })
  // an arrow from a sticky to nowhere yet, and an ellipse Rosa hasn't put in a section
  addPart(doc, 'arrow', { from: 'n4', toX: 1400, toY: 600, by: SAM })
  addPart(doc, 'shape', { x: 120, y: 520, w: 140, h: 80, text: 'Fraud check', shape: 'ellipse', by: ROSA })
  // Rosa's photo of the whiteboard in the office: artifact 7 of the thread, which the board names and never holds
  addPart(doc, 'image', { x: 900, y: 660, w: 320, h: 240, text: 'office-whiteboard.jpg', artifact: 7, version: 1, by: ROSA })
  return doc
}
