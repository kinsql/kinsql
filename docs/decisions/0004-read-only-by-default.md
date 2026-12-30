# 0004. Read-only by default, enforced by the server

Date: 2026-12-29. State: accepted.

## Context

A mistake in a client can destroy data of production. Looking at the text of a query is not enough to know if it writes.

## Decision

Every connection starts as read-only. The server enforces it, and it is checked when connecting. The text is also checked,
to refuse what a read-only transaction does not cover. Writing will be turned on for each connection, and always visible.
Nothing that writes is repeated by itself, and an uncertain end is shown as such.

## Consequences

- Some queries that only read are refused, like several statements together.
- A server that cannot refuse changes cannot be used.
- An account that can only read is still the best protection.
