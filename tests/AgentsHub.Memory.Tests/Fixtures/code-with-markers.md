---
name: script-snippets
description: Snippets that look like markdown inside code
metadata:
  type: reference
---

The backup script is run like this:

```powershell
# not a heading
---
**Why:** inside code, not a field
[[not-a-link-in-code]]
~~~
still code
```

~~~
- not a list item
~~~

After the code, a paragraph that links to [[real-link]].
