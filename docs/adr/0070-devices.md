# 0070 - Devices are written down, and the server remembers since when something is away

- Status: accepted
- Date: 2027-01-02

## Context

The resources show what is set up (ADR 0051). A laptop, a phone or a server nobody uses yet could not be
added, a stage repeated the address of its server, and "does not answer" had no memory (issue #47).

## Decision

- A **device** has a name, a kind (server, computer, phone, service), how people get to it, what it is connected
  with, and maybe an address. It is not a connection (ADR 0055): it holds no credential and gives no right.
- A **stage can run on a device**. Then only the path is kept; when the device moves, its stages move with it.
- Every five minutes (`Reach:Minutes`, 0 switches it off) the server asks stages, connections and devices whether
  they answer. It keeps the last answer, since when there is none, and on how many days there was one. Of a
  device it only tries whether the port opens.
- Whether something away is worth a word, the rules of the person say (ADR 0069), as does when to remove it.
- Only administrators write devices, because the server knocks where they say.

## Not chosen

- Searching the network for devices: a later step, if at all.
