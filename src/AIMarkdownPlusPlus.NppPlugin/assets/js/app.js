// module-0: 호스트에 준비 완료만 알린다. 탭, 테마, 뷰어는 module-1 이후에 추가한다.
import { post } from './bridge.js';

window.addEventListener('error', (event) => {
  post('app.error', { message: event.message, source: event.filename || '', line: event.lineno || 0 });
});

post('app.ready', {});
