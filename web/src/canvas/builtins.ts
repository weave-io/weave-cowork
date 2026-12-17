// The built-in viewers and canvas kinds, declared once: the artifact canvas and its viewers (the server's ArtifactCanvas declares the same
// viewer ids and which file extensions each takes), Changes and Preview, an agent's workspace live from its runner (the server's ChangesCanvas,
// PreviewCanvas), Document, written in together (DocumentCanvas), and Whiteboard, drawn on together (WhiteboardCanvas).
import { Braces, File, FileText, FileType, Image as ImageIcon, Table2 } from 'lucide-vue-next'
import { declareCanvasKind, declareViewer } from './registry'
import { artifactKind } from './artifact-kind'
import { changesKind } from './changes-kind'
import { previewKind } from './preview-kind'
import { documentKind } from './document-kind'
import { whiteboardKind } from './whiteboard-kind'
import PageViewer from '@/components/canvas/viewers/PageViewer.vue'
import PdfViewer from '@/components/canvas/viewers/PdfViewer.vue'
import ImageViewer from '@/components/canvas/viewers/ImageViewer.vue'
import DocumentViewer from '@/components/canvas/viewers/DocumentViewer.vue'
import TableViewer from '@/components/canvas/viewers/TableViewer.vue'
import DataViewer from '@/components/canvas/viewers/DataViewer.vue'
import FileViewer from '@/components/canvas/viewers/FileViewer.vue'
import WordViewer from '@/components/canvas/viewers/WordViewer.vue'

declareViewer({ id: 'html', chip: 'html', words: 'page', icon: File, thumbnail: 'page', source: 'url', component: PageViewer })
declareViewer({ id: 'markdown', chip: 'md', words: 'document', icon: FileText, thumbnail: 'icon', source: 'text', component: DocumentViewer })
declareViewer({ id: 'image', chip: 'image', words: 'image', icon: ImageIcon, thumbnail: 'image', source: 'url', component: ImageViewer })
declareViewer({ id: 'svg', chip: 'svg', words: 'image', icon: ImageIcon, thumbnail: 'image', source: 'url', component: ImageViewer })
declareViewer({ id: 'csv', chip: 'csv', words: 'table', icon: Table2, thumbnail: 'icon', source: 'text', component: TableViewer })
declareViewer({ id: 'json', chip: 'json', words: 'data', icon: Braces, thumbnail: 'icon', source: 'text', component: DataViewer })
declareViewer({ id: 'pdf', chip: 'pdf', words: 'PDF', icon: FileType, thumbnail: 'icon', source: 'url', component: PdfViewer })
declareViewer({ id: 'word', chip: 'docx', words: 'Word document', icon: FileText, thumbnail: 'icon', source: 'url', component: WordViewer })
declareViewer({ id: 'file', chip: 'file', words: 'file', icon: File, thumbnail: 'icon', source: 'none', component: FileViewer })

declareCanvasKind(artifactKind)
declareCanvasKind(changesKind)
declareCanvasKind(previewKind)
declareCanvasKind(documentKind)
declareCanvasKind(whiteboardKind)
