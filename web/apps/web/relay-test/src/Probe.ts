import { graphql } from "relay-runtime";

export const probe = graphql`
  query ProbeQuery {
    viewer {
      name
    }
  }
`;
