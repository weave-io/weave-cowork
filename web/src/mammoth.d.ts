// mammoth's browser build (a Word file's text and structure as HTML, for the Word viewer): the part of its API CoWork uses.
declare module 'mammoth/mammoth.browser' {
  const mammoth: { convertToHtml(input: { arrayBuffer: ArrayBuffer }): Promise<{ value: string; messages: unknown[] }> }
  export default mammoth
}
