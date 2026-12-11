"""OpenAI 호환 서버 흉내. smoke test의 AIMDPP_SMOKE_AI=settings로 로컬 모델 흐름을 끝까지 확인할 때 쓴다.

    python -I scripts/fake-openai-server.py 18434 <요청 기록 파일>

GET /v1/models는 모델 목록을, POST /v1/chat/completions는 코드 블록이 든 답을 SSE로 흘려보낸다.
도구(tools)를 받으면 먼저 list_files를 조각으로 나눠 부르고, 결과(role "tool")를 받으면 그 글자 수를 답한다.
fake-notools 모델은 도구를 주면 Ollama처럼 "does not support tools" 400을 돌려준다.
받은 요청(메서드, 경로, Authorization 헤더, 본문)을 한 줄씩 JSON으로 기록 파일에 남긴다.
127.0.0.1에서만 듣는다. 실제 모델은 부르지 않는다.
"""
import json
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 18434
LOG = sys.argv[2] if len(sys.argv) > 2 else None
MODELS = ['fake-llama', 'fake-qwen', 'fake-notools']
ANSWER = ['로컬 서버의 답입니다.\n\n', '```powershell\n', 'Get-ChildItem\n', '```\n']


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def record(self, body=None):
        if not LOG:
            return
        with open(LOG, 'a', encoding='utf-8') as f:
            f.write(json.dumps({'method': self.command, 'path': self.path,
                                'auth': self.headers.get('Authorization'), 'body': body}, ensure_ascii=False) + '\n')

    def reply_error(self, status, payload):
        data = json.dumps(payload).encode()
        self.send_response(status)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        self.record()
        if self.path != '/v1/models':
            self.send_response(404)
            self.end_headers()
            return
        data = json.dumps({'object': 'list', 'data': [{'id': m, 'object': 'model'} for m in MODELS]}).encode()
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get('Content-Length', 0))))
        self.record(body)
        if body.get('model') == 'fake-notools' and body.get('tools'):
            self.reply_error(400, {'error': {'message': 'registry.ollama.ai/library/fake-notools:latest does not support tools',
                                             'type': 'api_error'}})
            return
        if self.path != '/v1/chat/completions' or body.get('model') not in MODELS:
            data = json.dumps({'error': 'model "%s" not found, try pulling it first' % body.get('model')}).encode()
            self.send_response(404)
            self.send_header('Content-Type', 'application/json')
            self.send_header('Content-Length', str(len(data)))
            self.end_headers()
            self.wfile.write(data)
            return

        self.send_response(200)
        self.send_header('Content-Type', 'text/event-stream')
        self.end_headers()

        def send(payload):
            self.wfile.write(('data: ' + payload + '\n\n').encode())
            self.wfile.flush()

        def delta(value, finish=None):
            send(json.dumps({'model': body['model'], 'choices': [{'index': 0, 'delta': value, 'finish_reason': finish}]}))

        last = (body.get('messages') or [{}])[-1]
        if body.get('tools') and last.get('role') == 'user':
            # 실제 서버처럼 이름과 인자를 조각으로 나눠 보낸다.
            delta({'content': '목록을 볼게요.'})
            delta({'tool_calls': [{'index': 0, 'id': 'call_1', 'type': 'function',
                                   'function': {'name': 'list_files', 'arguments': ''}}]})
            delta({'tool_calls': [{'index': 0, 'function': {'arguments': '{"path": "", '}}]})
            delta({'tool_calls': [{'index': 0, 'function': {'arguments': '"pattern": null}'}}]})
            delta({}, 'tool_calls')
            send('[DONE]')
            return
        answer = ANSWER
        if last.get('role') == 'tool':
            answer = ['도구 결과 %d자를 받았습니다.\n\n' % len(last.get('content') or '')] + ANSWER[1:]
        for part in answer:
            delta({'content': part})
        send(json.dumps({'choices': [{'index': 0, 'delta': {}, 'finish_reason': 'stop'}],
                         'usage': {'prompt_tokens': 5, 'completion_tokens': 9}}))
        send('[DONE]')


ThreadingHTTPServer(('127.0.0.1', PORT), Handler).serve_forever()
