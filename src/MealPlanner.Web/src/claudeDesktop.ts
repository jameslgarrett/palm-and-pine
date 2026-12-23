import type { ClaudeKey } from './api'

// A fixed version, because this program is handed the key. --no-oauth needs 0.18 or newer.
const connector = 'mcp-remote@0.19.0'

// Opened through a web address (docs/remote-access.md), the MCP server is there too. Otherwise it is on this computer only.
export const worksFromAnywhere = () => window.location.protocol === 'https:'

/** What goes in claude_desktop_config.json. The same as claude-desktop/claude_desktop_config.json, with this key in it. */
export function claudeDesktopConfig({ key, address }: ClaudeKey & { key: string }) {
  const url = worksFromAnywhere() ? `${window.location.origin}/mcp` : address
  return JSON.stringify({
    mcpServers: {
      mealplanner: {
        command: 'npx',
        args: ['-y', connector, url, '--no-oauth', '--header', 'Authorization:${MEALPLANNER_KEY}'],
        env: { MEALPLANNER_KEY: `Bearer ${key}` },
      },
    },
  }, null, 2)
}
