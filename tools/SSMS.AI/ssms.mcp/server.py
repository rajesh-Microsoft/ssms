from mcp.server.fastmcp import FastMCP

mcp = FastMCP("smms")

DUES = {"A-101": 4500, "A-102": 0, "B-201": 12750}

@mcp.tool()
def get_pending_dues(flat: str) -> dict:
    """Get the pending maintenance dues in INR for one flat of the housing society.

    Args:
        flat: Flat number, for example A-101.
    """
    amount = DUES.get(flat.strip().upper())
    if amount is None:
        return {"error": f"Flat '{flat}' not found"}
    return {"flat": flat, "pendingAmountInr": amount}

if __name__ == "__main__":
    mcp.run(transport="stdio")