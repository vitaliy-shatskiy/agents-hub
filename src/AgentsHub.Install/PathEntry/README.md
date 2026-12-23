# PathEntry

`MachinePath` puts `<DataDir>\bin\current\cli` at the end of the machine Path and takes it out again.

- A first install adds it after its last step, once the journal is gone: a failed write is a warning line, the install stands. An upgrade never touches Path.
- The uninstall removes it before it deletes the service's registration. An entry that may still be there keeps `<DataDir>`: any user could make that directory again, and it would lie on the machine Path.
- A directory with a semicolon would be two entries: the plan of a first install blocks it (exit 2) unless `--no-path` is given, and `Add` refuses it.
- An entry is ours when it names our directory after the machine's variables are expanded and the path is normalised (`..`, slashes, quotes, a trailing backslash). A variable of the user counts for nothing, a plain REG_SZ value is not expanded, and an entry that is no full path stays.
- The value is read unexpanded and written back in its own kind (REG_SZ or REG_EXPAND_SZ; a missing value becomes REG_EXPAND_SZ). Any other kind is left alone and reported.
- Another program that writes Path between the read and the write loses its change: the two stand next to each other, with no other work in between.
