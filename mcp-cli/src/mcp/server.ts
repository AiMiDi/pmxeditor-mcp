import { Server } from "@modelcontextprotocol/sdk/server/index.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { CallToolRequestSchema, ListToolsRequestSchema } from "@modelcontextprotocol/sdk/types.js";
import { BridgeClient, BridgeConfig, CLIENT_VERSION } from "../bridge/client.js";
import { OperationCatalog, defaultCatalog } from "../catalog/registry.js";
import { MCP_TOOLS, McpToolDispatcher } from "./tools.js";

export interface CreateMcpServerOptions {
  bridgeConfig?: BridgeConfig;
  bridgeClient?: BridgeClient;
  catalog?: OperationCatalog;
}

export function createPmxMcpServer(options: CreateMcpServerOptions = {}): Server {
  const bridge = options.bridgeClient ?? new BridgeClient(options.bridgeConfig);
  const catalog = options.catalog ?? defaultCatalog;
  const dispatcher = new McpToolDispatcher(bridge, catalog);

  const server = new Server(
    {
      name: "pmxeditor-agent",
      version: CLIENT_VERSION,
    },
    {
      capabilities: {
        tools: {},
      },
    }
  );

  server.setRequestHandler(ListToolsRequestSchema, async () => {
    return {
      tools: MCP_TOOLS,
    };
  });

  server.setRequestHandler(CallToolRequestSchema, async (request) => {
    const toolName = request.params.name;
    const args = (request.params.arguments ?? {}) as Record<string, unknown>;
    const result = await dispatcher.dispatch(toolName, args);
    return {
      content: result.content,
      ...(result.isError ? { isError: true } : {}),
    };
  });

  return server;
}

export async function startStdioMcpServer(options: CreateMcpServerOptions = {}): Promise<void> {
  const server = createPmxMcpServer(options);
  const transport = new StdioServerTransport();
  await server.connect(transport);
}
