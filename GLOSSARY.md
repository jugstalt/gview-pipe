# gView.Pipe Glossary

| Term | Meaning | Code |
|---|---|---|
| **Workflow** | A stored graph of nodes and connections; one JSON document. Only DAGs (no cycles). | `PipeWorkflow` |
| **Workflow group** | A folder for workflows, shown as a tile on the start page. A workflow is in at most one group; groups don't nest. Deleting a group keeps its workflows (without group). References between workflows use ids, so moving a workflow between groups breaks nothing. | `PipeWorkflowGroup`, `PipeWorkflow.GroupId`, `IPipeWorkflowGroupStore` |
| **Environment** | A named scenario such as `DEFAULT`, `TEST`, `STAGE`, `PROD`, listed in the instance configuration. The instance runs in one; groups and workflows set one or `inherit`. Selects which value of a variable applies. See ADR 0013. | `Pipe:Environments`, `Pipe:Environment` |
| **Effective environment** | The environment a workflow runs in by default: the first one set on workflow → group → instance. Manual runs may choose another; sub-workflows and error workflows take the caller's. | |
| **Variable** | A named value defined on instance, group or workflow level, with one value per environment; script node parameters override it. Resolved for the active environment first, then `DEFAULT`. Read as `$vars.NAME` in expressions and passed to scripts as process environment. Can be marked secret. | `$vars` |
| **Authentication mode** | How users sign in to the UI: `none`, `forms` (fixed users in `auth.config`) or `oidc` (identity provider, optionally with required roles). Webhooks and docs stay anonymous. See ADR 0014. | `PipeAuthenticationOptions.Mode` |
| **Node** | An instance of a node type inside a workflow, with its own parameters and settings. Has a unique `id` (for connections) and a unique `name` (for expressions). | `PipeWorkflowNode` |
| **Node type** | The logic behind nodes, provided by a plugin class with `[PipeNode("guid", …)]`. Workflows reference it by that GUID. | `IPipeNode`, `PipeNodeDescriptor` |
| **Type version** | Parameter version of a node type. Older workflow nodes are migrated before execution. | `PipeNodeAttribute.Version`, `IPipeNodeMigration` |
| **Port** | Named input or output of a node. The default port is `main`; `error` is added when a node routes failures to an output. | `PipePort`, `PipePorts` |
| **Connection** | Links an output port of one node to an input port of another. | `PipeConnection` |
| **Item** | The unit of data on a connection: a JSON object plus optional binary attachments. Nodes receive and emit lists of items. | `PipeItem` |
| **Binary** | File content attached to an item. The item only holds a reference; the bytes live in the execution's binary store. | `PipeBinaryRef`, `IPipeBinaryStore` |
| **Record set** | One item that stands for many records, which lie in the data source (`query`) or in a binary of the execution (`file`). A node with a set on its input processes the records and outputs a set again. See ADR 0049. | `$set` |
| **Record** | One entry of a record set: a JSON object in the shape of its source plus named binary fields with a type, e.g. a geometry as WKB. | |
| **Parameters** | Configuration of a node. Declared as a POCO class (`IPipeNode<TParameters>`), stored as JSON. String values may contain expressions. | `PipeParameterAttribute` |
| **Expression** | `{{ … }}` inside a parameter value: JavaScript, evaluated per item in a sandbox. Variables: `$json`, `$input`, `$node["Name"].json` / `.all`, `$itemIndex`, `$now`, `$workflow`, `$execution`. | `IPipeExpressionEvaluator` |
| **Script** | A JavaScript function body run by a node (e.g. Code), with the same variables as expressions. | `IPipeScriptRunner` |
| **Trigger** | A node type that starts executions (manual, cron, webhook, sub-workflow call, error). Has no inputs. | `IPipeTriggerNode` |
| **Sub-workflow** | A workflow run by the Execute Workflow node of another execution, starting at its Execute Workflow Trigger. Shares the caller's binary store; nesting is limited (default 10). Calling it per item or per batch is how loops are built. | `IPipeNodeContext.ExecuteWorkflowAsync`, `IPipeSubWorkflowTrigger` |
| **Error workflow** | Workflow named in another workflow's settings; its Error Trigger runs when a triggered (not manual) run of that workflow fails. | `PipeWorkflowSettings.ErrorWorkflowId`, `IPipeErrorTrigger` |
| **Webhook** | Trigger that starts a workflow when `/webhook/{path}` is called. The path is unique across all active workflows. It answers immediately (202) or with the output of the last node. | `PipeWebhookRegistration`, `IPipeWebhookRouter` |
| **Node hint** | An info or warning a node shows in the editor depending on its parameters (e.g. the webhook URL). | `IPipeNodeHints` |
| **Node example** | A sample of what a node does: parameters, the world it needs (`given`), input and output items. Stored as `<NodeClass>.examples.json` next to the node, shown in the Examples tab of the node panel and in the node reference, and run by a test. See ADR 0043. | `PipeNodeExamplesAttribute`, `PipeNodeExample` |
| **Advanced parameter** | A parameter in the folded *Advanced* section of the node form; rarely needed. | `PipeParameterAttribute.Advanced` |
| **Conditional parameter** | A parameter shown only while another one has certain values (e.g. the CSV delimiter only for CSV). A hidden parameter keeps its value. | `PipeParameterAttribute.ShowWhen` |
| **Active workflow** | A workflow whose triggers are armed (e.g. its cron schedule runs). | `PipeWorkflow.Active`, `IPipeTriggerManager` |
| **Execution** | One run of a workflow, with status and output items per node. | `PipeExecution`, `PipeNodeRun` |
| **Start node** | Where an execution begins: the firing trigger, or for manual runs all nodes without incoming connections. Only nodes reachable from start nodes take part. | `PipeExecutionRequest.StartNodeId` |
| **Pin data** | Fixed output items of a node, per output port, stored in the workflow. In manual runs a pinned node is not executed and returns them; triggered runs ignore pin data. | `PipeWorkflow.PinData`, `PipeNodeRun.Pinned` |
| **Run to here** | A manual run limited to one node and the nodes it depends on. | `PipeExecutionRequest.TargetNodeId` |
| **File root** | A folder of the host released for Read File and Write File, by name. Nodes give a root and a relative path; nothing outside the roots is reachable. | `PipeCoreOptions.FileRoots`, `IPipeFileRoots` |
| **Script root** | A folder of the host released for Run Script and Run Scripts Folder, by name; separate from the file roots. | `PipeScriptsOptions.ScriptRoots` |
| **Git server** | A Gitea or GitHub owner (organization or user) released for Run Scripts Repo, by name, with the id of a Pipe credential; its repositories are cloned temporarily per run. | `PipeScriptsOptions.GitServers` |
| **Parameter options** | Values a node offers for a parameter, depending on its other parameters (e.g. the scripts in a folder); a string picks one, a `List<PipeSelection>` is an ordered on/off list. | `IPipeParameterOptions`, `PipeOptionsAttribute` |
| **Running executions** | The executions running in this process (and those finished in the last minute), with node states and live output; can be watched in the editor and stopped. | `IPipeRunningExecutions`, `PipeExecutionMonitor` |
| **Engine** | Executes a workflow graph; stores nothing. | `IPipeEngine` |
| **Runner** | Runs workflows like the app does: concurrency limit and execution history. | `IPipeWorkflowRunner` |
| **Credential** | Stored, encrypted secret data (API key, password, …) referenced by nodes via its id. | `PipeCredential` |
| **Credential type** | POCO class with `[PipeCredentialType("guid", …)]` describing the fields of a credential; `[Secret]` marks sensitive fields. | `PipeCredentialTypeDescriptor` |
| **Plugin** | An assembly with node types, credential types and optionally an `IPipePluginStartup`. Built-in plugins are loaded from the app folder, external ones from `plugins/<Name>/<Name>.dll` or from any folder listed in `Pipe:ExternalPlugins` (e.g. a gView GIS installation), each in its own load context. | `PipePluginCatalog` |
| **Portal** | The web app for users (not admins or editors): lists published workflows by category, offers their forms, shows the user's own runs and lets them stop them. A standalone Blazor Server host that reaches the backend only through the portal endpoints. | `/api/v1/portal` |
| **Published workflow** | A workflow with the switch *Publish in portal*; only these are visible to portal users. Its group is the category. | `PipeWorkflowSettings` |
| **Form Trigger** | Trigger node that declares the input fields of a workflow (text, number, boolean, date, choice) for the portal and emits their values as one item. | `IPipeTriggerNode` |
| **Result node** | Node that defines what a portal user sees at the end of a run (text, table or file download, own error message). Without it only the status is shown. | |
| **Delegation** | A key with the right `portal` may name the user it acts for (`X-Pipe-On-Behalf-Of`); the run is stored as started by `portal:<user>` and lists and cancel are filtered by it. | `PipeApiRights` |
