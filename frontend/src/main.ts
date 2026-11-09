import { createApp } from 'vue';
import { createWebHistory } from 'vue-router';
import App from './App.vue';
import { installRouteAnnouncer } from './app/routeAnnouncer';
import { ServicesKey, createBrowserServices } from './app/services';
import { wireSessionNavigation } from './app/sessionNavigation';
import { SessionNoticeKey } from './app/sessionNotice';
import { wireUnreadPolling } from './app/unreadWiring';
import { createAppRouter } from './router';
import './styles/tokens.css';
import './styles/base.css';

const services = createBrowserServices(import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000');
const router = createAppRouter(createWebHistory(), () => services.store.read());
installRouteAnnouncer(router);
const { notice } = wireSessionNavigation(services, router, () => window.location.reload());
wireUnreadPolling(services);

createApp(App).provide(ServicesKey, services).provide(SessionNoticeKey, notice).use(router).mount('#app');
