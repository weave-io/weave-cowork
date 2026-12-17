// A pen stroke's outline, drawn with perfect-freehand (MIT): the points a pen or a finger made become a filled shape whose width follows the
// pen's speed, as SVG path data. Pure: testable.
import { getStroke } from 'perfect-freehand'
import type { Point } from './geometry'

export const PEN_SIZE = 4

/** The SVG path of a stroke through these points (board pixels). */
export function penPath(points: Point[], size = PEN_SIZE): string {
  if (!points.length) return ''
  const outline = getStroke(points, { size, thinning: 0.5, smoothing: 0.5, streamline: 0.5, simulatePressure: true, last: true })
  if (outline.length < 2) return ''
  const f = (n: number) => Math.round(n * 10) / 10
  let d = `M${f(outline[0][0])} ${f(outline[0][1])}Q`
  for (let i = 0; i < outline.length; i++) {
    const [x0, y0] = outline[i], [x1, y1] = outline[(i + 1) % outline.length]
    d += `${f(x0)} ${f(y0)} ${f((x0 + x1) / 2)} ${f((y0 + y1) / 2)} `
  }
  return `${d.trimEnd()}Z`
}
