# 0007. Parameters are written :name

Date: 2027-01-02. State: accepted.

## Context

People write queries with a part that changes, and want to be asked for it. Each database has its own marks: `?` in MySQL, `$1` in
PostgreSQL, and `?`, `:name`, `@name` or `$name` in SQLite. A query should not change because of the database, and a script that
worked before has to do exactly the same.

## Decision

A parameter is `:` and a name, in all the databases, and only **where nothing else than a value could be**: after an operator, a
parenthesis, a comma, or a word like `WHERE`, `AND` or `LIMIT`. In case of doubt, it is not a parameter.

| Other marks | Why not |
|---|---|
| `?` | It has no name, so the question could not say what it asks. In PostgreSQL it is an operator of JSON |
| `$1`, `$name` | It has no name, or it is the start of a dollar quote |
| `@name` | It is a variable of MySQL |
| `${name}` | It looks like a text that is pasted. Here it is only for snippets, where that is what happens |

These are never parameters: what is inside a text, a name, a comment or a dollar quote, `::`, `:=`, `:1`, the parts of an array like
`[1:n]`, the keys of `JSON_OBJECT`, the body of a routine and its labels, and the comments that MySQL runs. Inside the brackets of an
array, a parenthesis makes it clear: `[1:(:last)]`.

- The names know capitals from small letters. The same name has one value in everything that runs together.
- The first type is text, and a whole number after `LIMIT` and similar words. The type is chosen by the user and never guessed from what is
  written, because `007` can be a code.
- In PostgreSQL a text goes without a type, so the server gives it the one of the column. In MySQL and MariaDB the driver writes the value
  in the text, escaped by itself and following the mode of the session: preparing the statement in the server would refuse some of them.
- SQLite already has `:name`. Before, a query with one failed because it had no value. Now it is asked.
- The preferences can turn it off. Then the text is sent as it is written.

## Consequences

- A place where a parameter was expected and is not taken as one gives the error of the server. The window adds a hint.
- There are no built-in snippets. The suggestions already write the words, and each person has other queries.
- A file of SQL with parameters is refused instead of asking: the values of a file with thousands of statements would be hard to check.
