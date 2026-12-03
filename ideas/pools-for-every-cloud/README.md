# Pools for every cloud

**Status:** prototype · **Contexts:** Sandboxing · **Updated:** 2026-12-03

**In one line:** a team runs its sandboxes wherever it wants (its own machines, any Kubernetes, AWS Fargate, Azure,
E2B or Modal) through pools that speak the pool protocol, with SDKs that make a new pool only its cloud calls.

## Why

A self-hosted CoWork can't demand one way of running sandboxes. A team with one Linux box, a team on Fargate and a team
with a cluster should all work, without changes to CoWork.

## What's planned already, and what's still an idea

Stage 1 of `mockups/cowork/foundations-roadmap.html` is planned brief by brief: the podman pool hardened (1.1), the pool
contract v1 (1.2), the check suite (1.3), network and tokens for clouds (1.4), workspaces that can move (1.5), a
Kubernetes pool (1.6), and the rules for where a thread runs (1.7). Fargate comes after Kubernetes and needs a test
account.

Still ideas:

- **SDKs for .NET and Go** that do the connection, retries and state bookkeeping, so a pool writes only the cloud
  calls; a template to start one from.
- **Wrapping a pool** to add a team's own rules ("the payments API only runs in our vault network").
- **More kinds of pool**, when someone asks: Agent Substrate, Bedrock AgentCore Runtime Instances, Azure Container Apps
  sandboxes, E2B, Modal.
- **Numbers per pool** on "Where agents run": create and resume times, capacity and failures with reasons.

## How it fits CoWork

- The extension point in AGENTS.md: a new kind of pool is a separate process that implements the pool protocol and
  passes its checks, with no change to CoWork.

## Unknowns

Decisions 1 and 2 of the foundations plan, still open:

1. **How pools plug in.** Separate processes that connect out over the published protocol, in any language
   (recommended), .NET plugins in the server, or Kubernetes only.
2. **Which pools CoWork ships.** Podman, Kubernetes (agent-sandbox, on EKS, GKE and AKS) and Fargate built in, the rest
   as community pools (recommended), or a native pool per cloud service from the start.

## Where it came from

- The foundations plan, "The sandbox contract" and "Pools by cloud" (`mockups/cowork/foundations-plan.html`), and its
  prototype screens "Where agents run" and "Add a pool and run the checks" (`mockups/cowork/foundations.html`).

## History

- 2026-11-29 · prototype · in the foundations plan and prototype.
- 2026-12-03 · moved here, the parts not already planned as stage 1 briefs.
