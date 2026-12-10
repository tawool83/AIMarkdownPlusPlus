# 실행되면 안 되는 것

아래 어느 것도 경고창을 띄우면 안 된다.

<script>alert('script tag')</script>

<img src="x" onerror="alert('onerror')">

<a href="javascript:alert('javascript link')">javascript 링크</a>

[file 링크](file:///C:/Windows/win.ini)

<iframe src="https://example.com"></iframe>
