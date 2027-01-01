# 0055 - Connections: set up once, shared, with people who take care

- Status: accepted
- Date: 2027-01-01

## Context

Address and token of GitHub or Azure DevOps stood at every repository and every backlog,
the target of a server at every stage. The page Resources showed only a part of it and
could change nothing. A token had to be written into the environment of the server by hand.
Nobody could see what belongs to everybody, what to one project, and whom to ask.

## Decision

- A **connection** is a code host, a tracker or a server. Repositories, backlogs and stages
  choose one. They keep copies of its address and credential reference, so that runs read
  them as before; saving the connection updates the copies.
- **For whom**: all projects, several, or one. A project cannot choose what is not shared
  with it, and a connection cannot be taken from a project that still uses it.
- **Who takes care** is named per occasion, each with any number of people: it does not
  answer (`Outage`), address or credential must change (`Access`), a project wants to use it
  (`Use`). Without a name it is the administrators, and the page says so. When something is
  wrong it marks the occasion that applies. Model endpoints and stages have the first two.
- For a connection the duties are also rights: `Access` changes address and credential,
  `Use` the projects. Administrators do everything, and only they add, delete, name people
  and name variables of the server, since a variable can hold the secret of something else.
- **Tokens** can be entered in the UI. They are encrypted with keys in a volume of the API
  (`api-keys`) and never given out. Variables still work (ADR 0012). Keys of servers stay
  variables of the service `stages`, which the API has no access to.
- A credential goes only to the host of its connection.
- **Resources** shows everything and changes everything, also what belongs to one project;
  the forms are the ones of the project page.
- What was set up before gets a connection when the API starts, for just its projects.

## Not chosen

- **One owner per resource**: absent people would block it, and who repairs an outage is
  often not who decides about its use.
- **Copying nothing and looking up at each use**: more places to change for the same result.

## Consequences

Without the volume `api-keys` a restored database has unreadable tokens; they have to be
entered again. Back up both. Agents and model keys keep their variables for now.

## Update 2027-01-01: the page shows what an account reaches

- Each connection tells its account and the repositories and ticket projects that account
  reaches (`GET /api/connections/{id}/content`, `ConnectionContents`), who uses them and which are free.
  The map shows a few of the free ones, the details all of them, up to five pages per service.
- "Use" opens the form of a repository or backlog with everything filled in.
- Everybody signed in sees the names, as everybody may already choose the connection.
- A service tells what the **account** may do, not what the token may; only "read only" is certain.
- The parts of AgentFlowCode itself (ADR 0058) are on the page too, as built in.
