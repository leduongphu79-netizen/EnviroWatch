import type { InjectionKey, ShallowRef } from 'vue';

export const SessionNoticeKey: InjectionKey<ShallowRef<boolean>> = Symbol('session-notice');
