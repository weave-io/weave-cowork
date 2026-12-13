import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import App from './App.vue'
import '@fontsource-variable/inter'
import '@fontsource-variable/jetbrains-mono'
import './assets/main.css'
import './app.css'
import { initTheme } from './theme'
import './canvas'          // the canvas kinds and viewers, declared before anything draws a canvas
import { guardUnload } from './sending'

initTheme()
guardUnload()
const router = createRouter({
  history: createWebHistory(),
  routes: [{ path: '/:pathMatch(.*)*', component: { render: () => null } }],
})
createApp(App).use(router).mount('#app')
