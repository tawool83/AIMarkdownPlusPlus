# 코드 블록

```sql
SELECT id, name FROM users WHERE created_at > now() - interval '7 days';
```

```bash
for f in *.md; do echo "$f"; done
```

```powershell
Get-ChildItem -Recurse -Filter *.md | Select-Object -First 5
```

```json
{ "name": "AIMarkdownPlusPlus", "enabled": true, "count": 3 }
```

```csharp
public static int Add(int a, int b) => a + b;
```

```python
def add(a: int, b: int) -> int:
    return a + b
```

```yaml
services:
  web:
    image: nginx:latest
```

언어를 적지 않은 블록은 하이라이팅하지 않는다.

```
plain text <not html>
```

모르는 언어도 그대로 둔다.

```nosuchlang
whatever
```
